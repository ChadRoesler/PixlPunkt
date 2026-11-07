namespace PixlPunkt.Tests;

using System;
using System.Linq;
using FluentAssertions;
using FluentIcons.Common;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.History;
using PixlPunkt.Core.Logging;
using PixlPunkt.Core.Settings;
using Windows.Graphics;

/// <summary>
/// The recorder is what a crash log prints to show what led up to a crash, so it has to report what
/// actually happened and in what order, including the undos the undo stack cannot show.
/// </summary>
[TestFixture]
public class StepRecorderTests
{
    private sealed class FakeItem : IHistoryItem
    {
        public FakeItem(string description) => Description = description;
        public Icon HistoryIcon { get; set; }
        public string Description { get; }
        public bool ThrowOnUndo { get; init; }
        public void Undo() { if (ThrowOnUndo) throw new InvalidOperationException("undo failed"); }
        public void Redo() { }
    }

    [SetUp]
    public void Forget() => StepRecorder.Reset();

    [TearDown]
    public void LeaveItOff() => StepRecorder.Reset();

    private static string[] Steps() => StepRecorder.Recent().Select(s => $"{s.Action} {s.Detail}").ToArray();

    private static CanvasDocument NewDoc(string name) =>
        new(name, 8, 8, new SizeInt32 { Width = 4, Height = 4 }, new SizeInt32 { Width = 2, Height = 2 });

    [Test]
    public void RecordsPushesUndosAndRedos_InTheOrderTheyHappened()
    {
        var history = new UnifiedHistoryStack();
        history.Push(new FakeItem("Wand"));
        history.Push(new FakeItem("Scale"));
        history.Undo();
        history.Redo();
        history.Undo();

        Steps().Should().Equal("Push Wand", "Push Scale", "Undo Scale", "Redo Scale", "Undo Scale");
    }

    [Test]
    public void KeepsOnlyTheMostRecentSteps_ButCountsThemAll()
    {
        StepRecorder.Configure(3, recordAll: false);
        var history = new UnifiedHistoryStack();
        for (int i = 1; i <= 8; i++)
            history.Push(new FakeItem($"Step {i}"));

        var steps = StepRecorder.Recent();
        steps.Select(s => s.Detail).Should().Equal("Step 6", "Step 7", "Step 8");
        steps[^1].Number.Should().Be(8);
        StepRecorder.TotalRecorded.Should().Be(8);
    }

    [Test]
    public void ShrinkingTheCount_DropsTheOldest_AndGrowingKeepsWhatIsThere()
    {
        var history = new UnifiedHistoryStack();
        for (int i = 1; i <= 6; i++)
            history.Push(new FakeItem($"Step {i}"));

        StepRecorder.Configure(2, recordAll: false);
        StepRecorder.Recent().Select(s => s.Detail).Should().Equal("Step 5", "Step 6");

        StepRecorder.Configure(50, recordAll: false);
        history.Push(new FakeItem("Step 7"));
        StepRecorder.Recent().Select(s => s.Detail).Should().Equal("Step 5", "Step 6", "Step 7");
    }

    [TestCase(0, StepRecorder.MinCapacity)]
    [TestCase(-5, StepRecorder.MinCapacity)]
    [TestCase(100000, StepRecorder.MaxCapacity)]
    public void Configure_ClampsTheCount(int asked, int expected)
    {
        StepRecorder.Configure(asked, recordAll: false);

        StepRecorder.Capacity.Should().Be(expected);
    }

    [Test]
    public void NewSettings_DefaultToTheDefaultCount_WithRecordAllOff()
    {
        var s = new AppSettings();

        s.RecordedStepCount.Should().Be(StepRecorder.DefaultCapacity);
        s.RecordAllSteps.Should().BeFalse();
    }

    [Test]
    public void AnUndoThatThrows_IsStillTheLastStep()
    {
        var history = new UnifiedHistoryStack();
        history.Push(new FakeItem("Scale") { ThrowOnUndo = true });

        history.Invoking(h => h.Undo()).Should().Throw<InvalidOperationException>();

        Steps().Last().Should().Be("Undo Scale");
    }

    [Test]
    public void AGroup_IsOneStep()
    {
        var history = new UnifiedHistoryStack();
        history.BeginGroup("Paste Layers");
        history.Push(new FakeItem("Layer 1"));
        history.Push(new FakeItem("Layer 2"));
        history.EndGroup();

        Steps().Should().ContainSingle().Which.Should().Be("Push Paste Layers");
    }

    [Test]
    public void Clear_IsRecorded_OnlyWhenThereWasSomethingToClear()
    {
        var history = new UnifiedHistoryStack();
        history.Clear();
        StepRecorder.Recent().Should().BeEmpty();

        history.Push(new FakeItem("Scale"));
        history.Clear();

        StepRecorder.Recent().Last().Action.Should().Be("Clear");
    }

    [Test]
    public void HistorySteps_FollowTheDocument_AcrossDocuments_AndThroughARename()
    {
        var a = NewDoc("Face");
        var b = NewDoc("Tiles");

        a.History.Push(new FakeItem("One"));
        b.History.Push(new FakeItem("Two"));
        a.Name = "Face Final";
        a.History.Push(new FakeItem("Three"));

        StepRecorder.Recent().Select(s => s.Document).Should().Equal("Face", "Tiles", "Face Final");
    }

    [Test]
    public void Actions_AreIgnored_UnlessRecordAllIsOn()
    {
        StepRecorder.RecordAction("Tool", "brush -> wand");
        StepRecorder.Recent().Should().BeEmpty();

        StepRecorder.Configure(StepRecorder.DefaultCapacity, recordAll: true);
        StepRecorder.RecordAction("Tool", "brush -> wand");

        Steps().Should().Equal("Tool brush -> wand");
    }

    [Test]
    public void Actions_AndHistory_ShareOneTimeline()
    {
        StepRecorder.Configure(StepRecorder.DefaultCapacity, recordAll: true);
        var history = new UnifiedHistoryStack();

        StepRecorder.RecordAction("Tool", "brush -> wand");
        history.Push(new FakeItem("Wand"));
        StepRecorder.RecordAction("Click", "wand at (3,4) left");
        history.Undo();

        Steps().Should().Equal("Tool brush -> wand", "Push Wand", "Click wand at (3,4) left", "Undo Wand");
    }

    [Test]
    public void Workspace_RecordsDocumentSwitches_AndCloses()
    {
        StepRecorder.Configure(StepRecorder.DefaultCapacity, recordAll: true);
        var workspace = new DocumentWorkspace();
        var a = NewDoc("Face");
        var b = NewDoc("Tiles");

        workspace.Add(a);
        workspace.Add(b);
        workspace.SetActive(a);
        workspace.SetActive(a);
        workspace.Close(b);

        Steps().Should().Equal("Document Face", "Document Tiles", "Document Face", "Close document Tiles");
    }

    [Test]
    public void Document_RecordsALayerChange_Once()
    {
        var doc = NewDoc("Face");
        StepRecorder.Configure(StepRecorder.DefaultCapacity, recordAll: true);
        doc.AddLayer("Ink");
        int afterAdd = StepRecorder.Recent().Count(s => s.Action == "Layer");
        afterAdd.Should().Be(1);
        StepRecorder.Recent().Last(s => s.Action == "Layer").Document.Should().Be("Face");

        doc.SetActiveLayer(doc.ActiveLayerIndex);

        StepRecorder.Recent().Count(s => s.Action == "Layer").Should().Be(afterAdd, "the same layer staying active is not a step");
    }

    [Test]
    public void Format_IsReadable()
    {
        StepRecorder.Configure(StepRecorder.DefaultCapacity, recordAll: true);
        var history = new UnifiedHistoryStack { OwnerName = () => "Face" };
        StepRecorder.RecordAction("Click", "wand at (3,4) left Shift", "Face");
        history.Push(new FakeItem("Scale {odd}"));
        history.Undo();

        var text = StepRecorder.Format();

        text.Should().Contain("Last 3 steps, oldest first (3 this session):");
        text.Should().Contain("Click wand at (3,4) left Shift in \"Face\"");
        text.Should().Contain("Push \"Scale {odd}\" [FakeItem] in \"Face\"");
        text.Should().Contain("Undo \"Scale {odd}\" [FakeItem] in \"Face\"");
        text.IndexOf("#1 ", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("#3 ", StringComparison.Ordinal), "oldest first");
    }

    [Test]
    public void Format_SaysSoWhenThereAreNoSteps()
    {
        StepRecorder.Format().Should().Be("Steps: none this session.");
    }
}
