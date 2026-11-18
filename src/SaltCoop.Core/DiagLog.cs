using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace SaltCoop.Core
{
    /// <summary>Line-delimited JSON diagnostics, flushed per event so smoke scripts can follow a running game.</summary>
    public sealed class DiagLog : IDisposable
    {
        private readonly object _gate = new object();
        private readonly StreamWriter _writer;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public DiagLog(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        }

        public void Event(string name, object fields = null)
        {
            var sb = new StringBuilder(96);
            sb.Append("{\"t\":").Append(_clock.Elapsed.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture));
            sb.Append(",\"event\":");
            AppendValue(sb, name);
            if (fields != null)
            {
                foreach (var p in fields.GetType().GetProperties())
                {
                    sb.Append(',');
                    AppendValue(sb, p.Name);
                    sb.Append(':');
                    AppendValue(sb, p.GetValue(fields, null));
                }
            }
            sb.Append('}');
            lock (_gate) _writer.WriteLine(sb.ToString());
        }

        public void Dispose()
        {
            lock (_gate) _writer.Dispose();
        }

        private static void AppendValue(StringBuilder sb, object value)
        {
            switch (value)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case string s: AppendString(sb, s); break;
                case float f: sb.Append(f.ToString("R", CultureInfo.InvariantCulture)); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case IFormattable n when !(value is Enum): sb.Append(n.ToString(null, CultureInfo.InvariantCulture)); break;
                case System.Collections.IEnumerable items:
                    sb.Append('[');
                    var first = true;
                    foreach (var item in items)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        AppendValue(sb, item);
                    }
                    sb.Append(']');
                    break;
                default: AppendString(sb, value.ToString()); break;
            }
        }

        private static void AppendString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
