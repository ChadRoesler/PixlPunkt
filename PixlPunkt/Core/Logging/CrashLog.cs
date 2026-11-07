using System;

namespace PixlPunkt.Core.Logging
{
    /// <summary>
    /// Writes an unhandled exception to the log along with what led up to it. A stack trace only
    /// shows the last step of a crash that took several to set up.
    /// </summary>
    public static class CrashLog
    {
        /// <summary>
        /// Logs the exception, then the recent steps as a separate entry directly under it, so a
        /// problem with the steps can never cost the exception itself.
        /// </summary>
        /// <param name="source">Which handler caught it.</param>
        /// <param name="exception">The exception.</param>
        public static void Write(string source, Exception exception)
        {
            LoggingService.Fatal(source, exception);

            try
            {
                string steps = StepRecorder.Format();

                // As a value rather than the message: a description can contain braces, and the
                // message would be read as a template.
                LoggingService.Fatal("{Steps}", steps);
                System.Diagnostics.Debug.WriteLine(steps);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CrashLog] Could not write the recent steps: {ex.Message}");
            }
        }
    }
}
