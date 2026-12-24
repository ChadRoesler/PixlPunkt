namespace PixlPunkt.Tests;

using System;
using System.Linq;
using FluentAssertions;
using FluentIcons.Common;
using PixlPunkt.Core.History;

/// <summary>
/// A push that arrives while the stack is in the middle of an undo or a redo.
/// </summary>
/// <remarks>
/// History items raise document events as they apply (a selection item finishes with
/// <c>RaiseSelectionChanged</c>), and a listener that answers one of those by pushing a new item
/// used to wreck the timeline: the push cleared and disposed the redo stack and landed on top of
/// the undo stack, and then the item being undone was pushed onto the now-empty redo stack. One
/// undo, and the steps after it were gone with a stranger sitting where the cursor was.
/// The stack now refuses such a push. Whoever sent it has a bug of its own to fix, but the
/// timeline survives it.
/// </remarks>
[TestFixture]
public class HistoryReentrancyTests
{
    private sealed class Step : IHistoryItem
    {
        private readonly Action? _onUndo, _onRedo;
        public Step(string description, Action? onUndo = null, Action? onRedo = null)
        {
            Description = description; _onUndo = onUndo; _onRedo = onRedo;
        }
        public Icon HistoryIcon { get; set; }
        public string Description { get; }
        public void Undo() => _onUndo?.Invoke();
        public void Redo() => _onRedo?.Invoke();
    }

    private static string[] Timeline(UnifiedHistoryStack h) => h.GetTimeline().Select(i => i.Description).ToArray();

    [Test]
    public void PushDuringUndo_IsRefused_AndTheRedoStackSurvives()
    {
        var h = new UnifiedHistoryStack();
        h.Push(new Step("A"));
        h.Push(new Step("B", onUndo: () => h.Push(new Step("stranger"))));
        h.Push(new Step("C"));

        h.Undo();                                   // C, cleanly
        h.Undo();                                   // B, whose undo provokes a push

        Timeline(h).Should().Equal(new[] { "A", "B", "C" }, "the timeline is what the user did, nothing more");
        h.UndoCount.Should().Be(1);
        h.RedoCount.Should().Be(2, "C was undone first and must still be there to redo");
        h.RedoDescription.Should().Be("B");
    }

    [Test]
    public void PushDuringRedo_IsRefused_AndTheRestOfTheRedoStackSurvives()
    {
        var h = new UnifiedHistoryStack();
        h.Push(new Step("A"));
        h.Push(new Step("B", onRedo: () => h.Push(new Step("stranger"))));
        h.Push(new Step("C"));
        h.Undo(); h.Undo();                         // back to just A

        h.Redo();                                   // B, whose redo provokes a push

        Timeline(h).Should().Equal(new[] { "A", "B", "C" });
        h.UndoCount.Should().Be(2);
        h.RedoDescription.Should().Be("C", "redoing B must not cost the step after it");
    }

    [Test]
    public void JumpTo_LandsWhereItWasAsked_WhenEveryStepProvokesAPush()
    {
        var h = new UnifiedHistoryStack();
        int provoked = 0;
        // Capped so that an unguarded stack makes this test fail rather than spin for ever.
        void Provoke() { if (provoked++ < 50) h.Push(new Step("stranger")); }
        foreach (var name in new[] { "A", "B", "C", "D" })
            h.Push(new Step(name, onUndo: Provoke, onRedo: Provoke));

        h.JumpTo(1);

        h.AppliedCount.Should().Be(1);
        Timeline(h).Should().Equal(new[] { "A", "B", "C", "D" });

        h.JumpTo(4);

        h.AppliedCount.Should().Be(4);
        Timeline(h).Should().Equal(new[] { "A", "B", "C", "D" });
    }

    [Test]
    public void IsApplying_IsTrueOnlyWhileAnItemIsBeingUndoneOrRedone()
    {
        var h = new UnifiedHistoryStack();
        bool duringUndo = false, duringRedo = false;
        h.Push(new Step("A", onUndo: () => duringUndo = h.IsApplying, onRedo: () => duringRedo = h.IsApplying));

        h.IsApplying.Should().BeFalse();
        h.Undo();
        duringUndo.Should().BeTrue();
        h.IsApplying.Should().BeFalse();
        h.Redo();
        duringRedo.Should().BeTrue();
        h.IsApplying.Should().BeFalse();
    }

    [Test]
    public void AnUndoThatThrows_DoesNotLeaveTheStackRefusingPushes()
    {
        var h = new UnifiedHistoryStack();
        h.Push(new Step("A", onUndo: () => throw new InvalidOperationException("boom")));

        Action undo = () => h.Undo();
        undo.Should().Throw<InvalidOperationException>();

        h.IsApplying.Should().BeFalse();
        h.Push(new Step("B"));
        Timeline(h).Should().Equal(new[] { "A", "B" }, "the failed undo put A back, and the stack still takes work");
    }
}
