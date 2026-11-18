using System;
using System.Reflection;
using SaltCoop.Core;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class FrameGuardTests
    {
        [Fact]
        public void Run_NoFailure_KeepsCallingTheAction()
        {
            var calls = 0;
            var guard = new FrameGuard(e => throw new InvalidOperationException("must not report"));
            guard.Run(() => calls++);
            guard.Run(() => calls++);
            Assert.Equal(2, calls);
            Assert.False(guard.Failed);
        }

        [Fact]
        public void Run_Failure_IsContained_ReportedOnce_AndStopsFurtherCalls()
        {
            var calls = 0;
            string reported = null;
            var reports = 0;
            var guard = new FrameGuard(e => { reported = e; reports++; });

            guard.Run(() => { calls++; throw new InvalidOperationException("boom"); });
            guard.Run(() => calls++);

            Assert.Equal(1, calls);
            Assert.Equal(1, reports);
            Assert.True(guard.Failed);
            Assert.Contains("boom", reported);
            Assert.Contains("InvalidOperationException", reported);
        }

        [Fact]
        public void Describe_UnwrapsReflectionInvocation_SoTheRealCauseComesFirst()
        {
            var e = new TargetInvocationException(new ArgumentException("real cause"));
            var text = ExceptionText.Describe(e);
            Assert.StartsWith("System.ArgumentException: real cause", text);
        }

        [Fact]
        public void Describe_IncludesInnerExceptions()
        {
            var text = ExceptionText.Describe(new InvalidOperationException("outer", new ArgumentException("inner")));
            Assert.Contains("outer", text);
            Assert.Contains("inner", text);
        }
    }
}
