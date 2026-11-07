using System;
using System.Collections.Generic;
using System.Linq;
using PixlPunkt.Core.History;

namespace PixlPunkt.Core.Logging
{
    /// <summary>One thing that happened, as the step recorder saw it.</summary>
    /// <param name="Number">Position in this session's steps, counting from 1.</param>
    /// <param name="Time">Local time of the step.</param>
    /// <param name="Action">What kind of step: Push, Undo, Redo, Cancel, Clear, Tool, Click, ...</param>
    /// <param name="Detail">The history item's description, or what else there is to say about the step.</param>
    /// <param name="ItemType">The history item's type name, if the step has an item.</param>
    /// <param name="Document">The name of the document the step happened in, if known.</param>
    public sealed record RecordedStep(long Number, DateTime Time, string Action, string? Detail, string? ItemType, string? Document);

    /// <summary>
    /// A short rolling record of what has just happened, across every open document, in the order
    /// it happened. A crash log prints it to show what led up to the crash.
    /// </summary>
    /// <remarks>
    /// <para>
    /// History steps are always recorded. The undo stack cannot stand in for this: after an undo
    /// the step is still in the timeline, so "undo, undo, deselect" is indistinguishable from
    /// never having undone. Only text is held, never the items, so this cannot keep the pixel
    /// buffers of discarded history alive.
    /// </para>
    /// <para>
    /// With <see cref="RecordAll"/> on, steps that never reach history are recorded too (tool
    /// changes, document and layer switches, canvas clicks) and also written to the log as they
    /// happen, because something looking wrong does not crash and never gets a crash report.
    /// </para>
    /// </remarks>
    public static class StepRecorder
    {
        /// <summary>How many steps are kept until the settings say otherwise.</summary>
        public const int DefaultCapacity = 10;
        public const int MinCapacity = 1;
        public const int MaxCapacity = 500;

        private static readonly Queue<RecordedStep> _steps = new();
        private static readonly object _lock = new();
        private static int _capacity = DefaultCapacity;
        private static long _total;

        /// <summary>Whether steps that never reach history are recorded and logged live.</summary>
        public static bool RecordAll { get; private set; }

        /// <summary>How many recent steps are kept.</summary>
        public static int Capacity { get { lock (_lock) return _capacity; } }

        /// <summary>How many steps have been recorded this session, including those no longer kept.</summary>
        public static long TotalRecorded { get { lock (_lock) return _total; } }

        /// <summary>Applies the settings. Shrinking drops the oldest steps.</summary>
        public static void Configure(int capacity, bool recordAll)
        {
            lock (_lock)
            {
                _capacity = Math.Clamp(capacity, MinCapacity, MaxCapacity);
                while (_steps.Count > _capacity)
                    _steps.Dequeue();
                RecordAll = recordAll;
            }
        }

        /// <summary>
        /// Records a history step. Never throws: this runs inside history operations, and a failure
        /// to keep notes must not become a failure of the edit.
        /// </summary>
        public static void RecordHistory(string action, IHistoryItem? item, string? document)
        {
            try
            {
                Add(action, item?.Description, item?.GetType().Name, document);
            }
            catch
            {
                // See the summary.
            }
        }

        /// <summary>
        /// Records a step that never reaches history, if <see cref="RecordAll"/> is on, and writes
        /// it to the log. History steps are not logged here since the history stack logs its own.
        /// </summary>
        public static void RecordAction(string action, string detail, string? document = null)
        {
            if (!RecordAll) return;
            try
            {
                var step = Add(action, detail, null, document);
                LoggingService.Info("Step {Step}", Describe(step));
            }
            catch
            {
                // As RecordHistory: taking notes must never break what is being noted.
            }
        }

        private static RecordedStep Add(string action, string? detail, string? itemType, string? document)
        {
            lock (_lock)
            {
                while (_steps.Count >= _capacity)
                    _steps.Dequeue();
                var step = new RecordedStep(++_total, DateTime.Now, action, detail, itemType, document);
                _steps.Enqueue(step);
                return step;
            }
        }

        /// <summary>The kept steps, oldest first.</summary>
        public static IReadOnlyList<RecordedStep> Recent()
        {
            lock (_lock) return _steps.ToArray();
        }

        /// <summary>Back to how a session starts, for tests.</summary>
        internal static void Reset()
        {
            lock (_lock)
            {
                _steps.Clear();
                _total = 0;
                _capacity = DefaultCapacity;
                RecordAll = false;
            }
        }

        private static string Describe(RecordedStep s)
        {
            string what = s.ItemType != null ? $" \"{s.Detail}\" [{s.ItemType}]"
                : !string.IsNullOrEmpty(s.Detail) ? $" {s.Detail}"
                : "";
            string document = s.Document == null ? "" : $" in \"{s.Document}\"";
            return $"#{s.Number} {s.Time:HH:mm:ss.fff} {s.Action}{what}{document}";
        }

        /// <summary>The kept steps as a block of text for a log.</summary>
        public static string Format()
        {
            long total;
            RecordedStep[] steps;
            lock (_lock)
            {
                total = _total;
                steps = _steps.ToArray();
            }

            if (steps.Length == 0)
                return "Steps: none this session.";

            return $"Last {steps.Length} steps, oldest first ({total} this session):{Environment.NewLine}"
                + string.Join(Environment.NewLine, steps.Select(s => "  " + Describe(s)));
        }
    }
}
