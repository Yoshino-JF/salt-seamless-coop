using System;
using System.IO;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class DiagLogTests
    {
        private static string LogOneEvent(object fields)
        {
            var path = Path.Combine(Path.GetTempPath(), "diaglog-" + Guid.NewGuid().ToString("N"), "log.jsonl");
            using (var log = new DiagLog(path)) log.Event("x", fields);
            var line = File.ReadAllLines(path)[0];
            Directory.Delete(Path.GetDirectoryName(path), true);
            return line;
        }

        [Fact]
        public void Arrays_AreWrittenAsJsonArrays()
        {
            var line = LogOneEvent(new { a = new short[] { 1, -2 }, b = new[] { true, false }, c = new sbyte[0] });
            Assert.Contains("\"a\":[1,-2]", line);
            Assert.Contains("\"b\":[true,false]", line);
            Assert.Contains("\"c\":[]", line);
        }

        [Fact]
        public void Strings_AreNotTreatedAsArrays()
        {
            Assert.Contains("\"s\":\"ab\"", LogOneEvent(new { s = "ab" }));
        }
    }
}
