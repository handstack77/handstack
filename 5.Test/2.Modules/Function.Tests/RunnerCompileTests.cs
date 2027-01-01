using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using function.Builder;

using Xunit;

namespace Function.Tests
{
    public class RunnerCompileTests
    {
        private const string SourceFilePath = "sample/featureMain.cs";

        private static readonly byte[] AssemblyBytes = File.ReadAllBytes(typeof(RunnerCompileTests).Assembly.Location);

        [Fact]
        public async Task ConcurrentFirstCallsCompileOnce()
        {
            const int callerCount = 16;
            var compileCount = 0;
            var runner = new Runner((_, _) =>
            {
                Interlocked.Increment(ref compileCount);
                Thread.Sleep(200);
                return Tuple.Create<byte[]?, string?>(AssemblyBytes, null);
            });

            using var barrier = new Barrier(callerCount);
            var assemblies = await Task.WhenAll(Enumerable.Range(0, callerCount).Select(_ => Task.Factory.StartNew(() =>
            {
                barrier.SignalAndWait();
                return runner.GetFileAssembly(SourceFilePath);
            }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

            Assert.Equal(1, compileCount);
            Assert.NotNull(assemblies[0]);
            Assert.All(assemblies, assembly => Assert.Same(assemblies[0], assembly));
        }

        [Fact]
        public void FailedCompileIsRetriedOnNextCall()
        {
            var compileCount = 0;
            var runner = new Runner((_, _) => ++compileCount == 1
                ? Tuple.Create<byte[]?, string?>(null, "CS1002: ; expected")
                : Tuple.Create<byte[]?, string?>(AssemblyBytes, null));

            var exception = Assert.Throws<InvalidOperationException>(() => runner.GetFileAssembly(SourceFilePath));

            Assert.Equal("CS1002: ; expected", exception.Message);
            Assert.NotNull(runner.GetFileAssembly(SourceFilePath));
            Assert.Equal(2, compileCount);
        }

        [Fact]
        public async Task InvalidationDuringCompileForcesRecompile()
        {
            var compileCount = 0;
            using var started = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var runner = new Runner((_, _) =>
            {
                if (Interlocked.Increment(ref compileCount) == 1)
                {
                    started.Set();
                    release.Wait(TimeSpan.FromSeconds(10));
                }

                return Tuple.Create<byte[]?, string?>(AssemblyBytes, null);
            });

            var staleCall = Task.Run(() => runner.GetFileAssembly(SourceFilePath), TestContext.Current.CancellationToken);
            Assert.True(started.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            runner.FileAssemblyCache.TryRemove(SourceFilePath, out _);
            release.Set();
            var staleAssembly = await staleCall;

            Assert.NotSame(staleAssembly, runner.GetFileAssembly(SourceFilePath));
            Assert.Equal(2, compileCount);
        }
    }
}
