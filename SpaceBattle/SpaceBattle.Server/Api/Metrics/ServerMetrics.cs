using System.Globalization;
using System.Text;

namespace SpaceBattle.Server.Api.Metrics
{
    public sealed class ServerMetrics
    {
        private long _messagesTotal;
        private long _errorsTotal;
        private long _migrationsTotal;
        private long _hotReloadsTotal;
        private long _spectatorsTotal;

        public long MessagesTotal => Interlocked.Read(ref _messagesTotal);

        public long ErrorsTotal => Interlocked.Read(ref _errorsTotal);

        public long MigrationsTotal => Interlocked.Read(ref _migrationsTotal);

        public long HotReloadsTotal => Interlocked.Read(ref _hotReloadsTotal);

        public long SpectatorsTotal => Interlocked.Read(ref _spectatorsTotal);

        public void IncrementMessages()
        {
            Interlocked.Increment(ref _messagesTotal);
        }

        public void IncrementErrors()
        {
            Interlocked.Increment(ref _errorsTotal);
        }

        public void IncrementMigrations()
        {
            Interlocked.Increment(ref _migrationsTotal);
        }

        public void IncrementHotReloads()
        {
            Interlocked.Increment(ref _hotReloadsTotal);
        }

        public void IncrementSpectators()
        {
            Interlocked.Increment(ref _spectatorsTotal);
        }

        public void DecrementSpectators()
        {
            Interlocked.Decrement(ref _spectatorsTotal);
        }

        public string FormatPrometheus(int activeGames, int totalQueueDepth)
        {
            var sb = new StringBuilder();
            AppendMetric(sb, "spacebattle_messages_total", MessagesTotal);
            AppendMetric(sb, "spacebattle_active_games", activeGames);
            AppendMetric(sb, "spacebattle_queue_depth", totalQueueDepth);
            AppendMetric(sb, "spacebattle_errors_total", ErrorsTotal);
            AppendMetric(sb, "spacebattle_migrations_total", MigrationsTotal);
            AppendMetric(sb, "spacebattle_hot_reloads_total", HotReloadsTotal);
            AppendMetric(sb, "spacebattle_spectators_total", SpectatorsTotal);
            return sb.ToString();
        }

        private static void AppendMetric(StringBuilder sb, string name, long value)
        {
            sb.Append(name)
                .Append(' ')
                .Append(value.ToString(CultureInfo.InvariantCulture))
                .Append('\n');
        }
    }
}
