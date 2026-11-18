using System;
using System.Reflection;
using System.Text;

namespace SaltCoop.Core
{
    /// <summary>
    /// Keeps a mod failure from taking the game down: the first exception is reported once and the action is not called
    /// again, so a co-op bug ends the session rather than the player's game.
    /// </summary>
    public sealed class FrameGuard
    {
        private readonly Action<string> _report;

        public FrameGuard(Action<string> report) { _report = report; }

        public bool Failed { get; private set; }

        public void Run(Action action)
        {
            if (Failed) return;
            try
            {
                action();
            }
            catch (Exception e)
            {
                Failed = true;
                _report(ExceptionText.Describe(e));
            }
        }
    }

    public static class ExceptionText
    {
        /// <summary>Exception.ToString can itself fail while assemblies are half loaded, so build the text by hand.</summary>
        /// <summary>
        /// Exception.StackTrace can itself throw when the stack holds Harmony's dynamic methods; then list the frames by hand.
        /// </summary>
        private static string SafeStackTrace(Exception e)
        {
            try
            {
                return e.StackTrace ?? "";
            }
            catch (Exception)
            {
                var sb = new StringBuilder();
                try
                {
                    foreach (var frame in new System.Diagnostics.StackTrace(e, false).GetFrames() ?? new System.Diagnostics.StackFrame[0])
                    {
                        string name;
                        try
                        {
                            var m = frame.GetMethod();
                            name = m == null ? "?" : (m.DeclaringType?.FullName ?? "(dynamic)") + "." + m.Name;
                        }
                        catch (Exception) { name = "?"; }
                        sb.AppendLine("   at " + name);
                    }
                }
                catch (Exception inner) { sb.AppendLine("   (no stack: " + inner.GetType().Name + ")"); }
                return sb.ToString();
            }
        }

        public static string Describe(Exception e)
        {
            while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;

            var sb = new StringBuilder();
            for (; e != null; e = e.InnerException)
            {
                sb.AppendLine(e.GetType().FullName + ": " + e.Message);
                sb.AppendLine(SafeStackTrace(e));
                if (e is ReflectionTypeLoadException load)
                {
                    foreach (var inner in load.LoaderExceptions) sb.AppendLine("  " + inner?.Message);
                }
            }
            return sb.ToString();
        }
    }
}
