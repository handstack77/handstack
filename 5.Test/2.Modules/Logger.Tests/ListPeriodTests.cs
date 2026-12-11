using System;

using logger.DataClient;

using Xunit;

namespace Logger.Tests
{
    public class ListPeriodTests
    {
        private static readonly DateTime now = new(2026, 12, 11, 15, 30, 0);

        [Fact]
        public void BlankPeriodUsesDefaultStartAndNow()
        {
            var (startedAt, endedAt) = LoggerClient.NormalizeListPeriod(null, "", now, now.AddHours(-24));
            Assert.Equal("2026-12-10 15:30:00.000", startedAt);
            Assert.Equal("2026-12-11 15:30:00.000", endedAt);
        }

        [Fact]
        public void DateOnlyEndIncludesWholeDay()
        {
            var (startedAt, endedAt) = LoggerClient.NormalizeListPeriod("2026-12-01", "2026-12-05", now, now.AddHours(-24));
            Assert.Equal("2026-12-01 00:00:00.000", startedAt);
            Assert.Equal("2026-12-05 23:59:59.999", endedAt);
        }

        [Fact]
        public void ExplicitTimesAreKept()
        {
            var (startedAt, endedAt) = LoggerClient.NormalizeListPeriod("2026-12-01 08:00:00", "2026-12-05 09:10:11", now, now.AddHours(-24));
            Assert.Equal("2026-12-01 08:00:00.000", startedAt);
            Assert.Equal("2026-12-05 09:10:11.000", endedAt);
        }

        [Fact]
        public void UnparsableValuesAreNotReplaced()
        {
            var (startedAt, _) = LoggerClient.NormalizeListPeriod("not-a-date", "", now, now.AddHours(-24));
            Assert.Equal("not-a-date", startedAt);
        }
    }
}
