using System.ComponentModel.DataAnnotations;
using Common.Extensions.NpOn.CommonDb.Connections;
using Microsoft.Extensions.Logging;

namespace Common.Infrastructures.NpOn.SqliteExtCm.Connections;

public enum ESqliteJournalMode : byte
{
    [Display(Name = "Delete")] Delete = 0,
    [Display(Name = "Truncate")] Truncate = 1,
    [Display(Name = "Persist")] Persist = 2,
    [Display(Name = "Memory")] Memory = 3,
    [Display(Name = "Wal")] Wal = 4,
    [Display(Name = "Off")] Off = 5,
}

public enum ESqliteSynchronousMode : byte
{
    [Display(Name = "Off")] Off = 0,
    [Display(Name = "Normal")] Normal = 1,
    [Display(Name = "Full")] Full = 2,
    [Display(Name = "Extra")] Extra = 3,
}

public class SqliteConnectOptions : NpOnDbConnectOption<SqliteDriver>
{
    public ESqliteJournalMode JournalMode { get; private set; } = ESqliteJournalMode.Wal;
    public ESqliteSynchronousMode SynchronousMode { get; private set; } = ESqliteSynchronousMode.Normal;
    public int BusyTimeoutMs { get; private set; } = 5000;
    public bool ForeignKeysEnabled { get; private set; } = true;
    public int CacheSizeKb { get; private set; } = 16384;

    public SqliteConnectOptions SetJournalMode(ESqliteJournalMode mode)
    {
        JournalMode = mode;
        return this;
    }

    public SqliteConnectOptions SetSynchronousMode(ESqliteSynchronousMode mode)
    {
        SynchronousMode = mode;
        return this;
    }

    public SqliteConnectOptions SetBusyTimeoutMs(int busyTimeoutMs)
    {
        if (busyTimeoutMs < 0)
            throw new ArgumentOutOfRangeException(nameof(busyTimeoutMs), "BusyTimeoutMs cannot be negative.");
        BusyTimeoutMs = busyTimeoutMs;
        return this;
    }

    public SqliteConnectOptions SetForeignKeys(bool enabled)
    {
        ForeignKeysEnabled = enabled;
        return this;
    }

    public SqliteConnectOptions SetCacheSizeKb(int cacheSizeKb)
    {
        CacheSizeKb = cacheSizeKb;
        return this;
    }

    public bool IsInMemory =>
        !string.IsNullOrWhiteSpace(ConnectionString)
        && (ConnectionString.Contains(":memory:", StringComparison.OrdinalIgnoreCase)
            || ConnectionString.Contains("Mode=Memory", StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<string> BuildPragmaStatements()
    {
        var pragmas = new List<string>(4);
        if (!IsInMemory)
        {
            var journal = JournalMode switch
            {
                ESqliteJournalMode.Wal => "WAL",
                ESqliteJournalMode.Delete => "DELETE",
                ESqliteJournalMode.Truncate => "TRUNCATE",
                ESqliteJournalMode.Persist => "PERSIST",
                ESqliteJournalMode.Memory => "MEMORY",
                ESqliteJournalMode.Off => "OFF",
                _ => "WAL"
            };
            pragmas.Add($"PRAGMA journal_mode={journal};");
        }

        var sync = SynchronousMode switch
        {
            ESqliteSynchronousMode.Off => "OFF",
            ESqliteSynchronousMode.Normal => "NORMAL",
            ESqliteSynchronousMode.Full => "FULL",
            ESqliteSynchronousMode.Extra => "EXTRA",
            _ => "NORMAL"
        };
        pragmas.Add($"PRAGMA synchronous={sync};");
        pragmas.Add($"PRAGMA busy_timeout={BusyTimeoutMs};");
        pragmas.Add($"PRAGMA foreign_keys={(ForeignKeysEnabled ? "ON" : "OFF")};");
        if (CacheSizeKb > 0)
            pragmas.Add($"PRAGMA cache_size=-{CacheSizeKb};");

        return pragmas;
    }

    public override bool IsConnectValid()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            Logger.LogError("ConnectionString is required for {TypeName}", GetType().Name);
            return false;
        }
        return base.IsValid();
    }

    public override bool IsValid(string? propertyName = null)
    {
        return base.IsValid(propertyName) && !string.IsNullOrWhiteSpace(ConnectionString);
    }
}
