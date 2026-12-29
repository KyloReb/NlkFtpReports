using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// SQLite store for submitted tickets and their captured evidence.
/// All access is serialized through one lock; this is a small single-user
/// LAN tool, so a shared connection is simpler and safe.
/// </summary>
public class TicketDb : IDisposable, IEmailSubmissionStore
{
    private readonly string _connectionString;
    private readonly string _dbPath;
    private readonly object _sync = new();
    private readonly SqliteConnection _connection;

    public TicketDb(IOptions<NlkFtpSettings> settings)
    {
        var configured = string.IsNullOrWhiteSpace(settings.Value.TicketDbPath)
            ? Path.Combine("Data", "tickets.db")
            : settings.Value.TicketDbPath;

        _dbPath = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(AppContext.BaseDirectory, configured);

        var dir = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        }.ToString();

        _connection = new SqliteConnection(_connectionString);
        _connection.Open();
        lock (_sync)
        {
            Execute("PRAGMA journal_mode=WAL;");
            Execute("PRAGMA synchronous=NORMAL;");
            Execute("PRAGMA busy_timeout=5000;");
            CreateSchema();
            CreateEmailSchema();
            EnsureEvidenceColumns();
            EnsureDailyNumbers();
            EnsureIdentifiers();
        }
    }

    public string DatabasePath => _dbPath;

    public void Dispose() => _connection.Dispose();

    private void CreateSchema()
    {
        Execute(@"
            CREATE TABLE IF NOT EXISTS Tickets (
                Id              INTEGER PRIMARY KEY AUTOINCREMENT,
                BatchId         TEXT NOT NULL,
                SubmittedAtUtc  TEXT NOT NULL,
                CardEntered     TEXT NOT NULL DEFAULT '',
                CardNormalized  TEXT NOT NULL DEFAULT '',
                AccountEntered  TEXT NOT NULL DEFAULT '',
                AccountNormalized TEXT NOT NULL DEFAULT '',
                TraceEntered    TEXT NOT NULL DEFAULT '',
                TraceNormalized TEXT NOT NULL DEFAULT '',
                TransactionDate TEXT NOT NULL,
                Status          TEXT NOT NULL,
                MatchBasis      TEXT NOT NULL DEFAULT 'None',
                Confidence      TEXT NOT NULL DEFAULT 'Low',
                ReviewReason    TEXT NOT NULL DEFAULT '',
                MatchedLine     TEXT,
                HeaderLine      TEXT,
                ContextBefore   TEXT,
                ContextAfter    TEXT,
                LineNumber      INTEGER NOT NULL DEFAULT 0,
                SourceArchive   TEXT,
                SourceEntry     TEXT,
                EntryHash       TEXT,
                VerifiedAtUtc   TEXT,
                FailureReason   TEXT,
                SearchedScopes  TEXT NOT NULL DEFAULT '',
                HasReversal     INTEGER NOT NULL DEFAULT 0,
                DailyNumber     INTEGER NOT NULL DEFAULT 0,
                AccountName     TEXT NOT NULL DEFAULT '',
                MerchantName    TEXT NOT NULL DEFAULT '',
                SheetSent       INTEGER NOT NULL DEFAULT 0,
                SheetRow        INTEGER NOT NULL DEFAULT 0,
                SheetYear       INTEGER NOT NULL DEFAULT 0,
                SheetDirty      INTEGER NOT NULL DEFAULT 0,
                Amount          TEXT,
                Remarks         TEXT NOT NULL DEFAULT '',
                BssAmount       TEXT,
                BssTrace        TEXT,
                BssProcessed    INTEGER NOT NULL DEFAULT 0,
                BssProcessedAtUtc TEXT,
                BssScreenshot   TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_Tickets_Batch   ON Tickets(BatchId);
            CREATE INDEX IF NOT EXISTS IX_Tickets_Date    ON Tickets(TransactionDate);
            CREATE INDEX IF NOT EXISTS IX_Tickets_Card    ON Tickets(CardNormalized);
            CREATE INDEX IF NOT EXISTS IX_Tickets_Account ON Tickets(AccountNormalized);

            CREATE TABLE IF NOT EXISTS TicketEvents (
                Id       INTEGER PRIMARY KEY AUTOINCREMENT,
                TicketId INTEGER NOT NULL,
                AtUtc    TEXT NOT NULL,
                Message  TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS TicketEvidences (
                Id            INTEGER PRIMARY KEY AUTOINCREMENT,
                TicketId      INTEGER NOT NULL,
                LineNumber    INTEGER NOT NULL DEFAULT 0,
                MatchedLine   TEXT NOT NULL DEFAULT '',
                HeaderLine    TEXT NOT NULL DEFAULT '',
                ContextBefore TEXT NOT NULL DEFAULT '',
                ContextAfter  TEXT NOT NULL DEFAULT '',
                SourceArchive TEXT NOT NULL DEFAULT '',
                SourceEntry   TEXT NOT NULL DEFAULT '',
                EntryHash     TEXT NOT NULL DEFAULT '',
                Kind          TEXT NOT NULL DEFAULT 'Verified',
                ReviewReason  TEXT NOT NULL DEFAULT '',
                IsPrimary     INTEGER NOT NULL DEFAULT 0,
                IsDefault     INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_Evidence_Ticket ON TicketEvidences(TicketId);
        ");
    }

    /// <summary>Additive tables for review-first email intake; existing data untouched.</summary>
    private void CreateEmailSchema()
    {
        Execute(@"
            CREATE TABLE IF NOT EXISTS EmailSubmissions (
                MessageId       TEXT PRIMARY KEY,
                Sender          TEXT NOT NULL,
                Subject         TEXT,
                ReceivedUtc     TEXT,
                BodyText        TEXT,
                BodyHash        TEXT,
                Status          TEXT NOT NULL,
                MerchantName    TEXT,
                DerivedJson     TEXT,
                ParseWarning    TEXT,
                ReviewNote      TEXT,
                ReviewedAtUtc   TEXT,
                TicketId        INTEGER,
                ReplySentUtc    TEXT,
                ReplyTemplate   TEXT,
                ReplyMessageId  TEXT,
                ReplyTo         TEXT,
                CreatedUtc      TEXT NOT NULL,
                UpdatedUtc      TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_EmailSubmissions_Status ON EmailSubmissions(Status);

            CREATE TABLE IF NOT EXISTS EmailAttachments (
                Id            INTEGER PRIMARY KEY AUTOINCREMENT,
                MessageId     TEXT NOT NULL,
                FileName      TEXT NOT NULL,
                ContentType   TEXT NOT NULL DEFAULT '',
                Bytes         INTEGER NOT NULL DEFAULT 0,
                StoredPath    TEXT NOT NULL,
                Sha256        TEXT NOT NULL DEFAULT '',
                IsImage       INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_EmailAttachments_Message ON EmailAttachments(MessageId);

            CREATE TABLE IF NOT EXISTS EmailPollRuns (
                StartedUtc    TEXT NOT NULL,
                FinishedUtc   TEXT,
                Polled        INTEGER NOT NULL DEFAULT 0,
                New           INTEGER NOT NULL DEFAULT 0,
                Duplicate     INTEGER NOT NULL DEFAULT 0,
                Failed        INTEGER NOT NULL DEFAULT 0,
                ErrorMessage  TEXT
            );

            CREATE TABLE IF NOT EXISTS EmailInboxDeadLetters (
                Id            INTEGER PRIMARY KEY AUTOINCREMENT,
                MessageId     TEXT,
                Reason        TEXT NOT NULL,
                CapturedUtc   TEXT NOT NULL,
                Replayable    INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS InboxLease (
                Id            INTEGER PRIMARY KEY CHECK (Id = 1),
                OwnerInstance TEXT NOT NULL,
                ExpiresUtc    TEXT NOT NULL
            );
        ");
    }

    /// <summary>Adds columns introduced after the first release, if missing.</summary>
    private void EnsureEvidenceColumns()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "PRAGMA table_info(TicketEvidences)";
        using var reader = cmd.ExecuteReader();
        var hasIsDefault = false;
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), "IsDefault", StringComparison.OrdinalIgnoreCase))
                hasIsDefault = true;
        }
        reader.Close();
        if (!hasIsDefault)
            Execute("ALTER TABLE TicketEvidences ADD COLUMN IsDefault INTEGER NOT NULL DEFAULT 0");

        using var tickets = _connection.CreateCommand();
        tickets.CommandText = "PRAGMA table_info(Tickets)";
        using var ticketReader = tickets.ExecuteReader();
        var hasReversal = false;
        while (ticketReader.Read())
        {
            if (string.Equals(ticketReader.GetString(1), "HasReversal", StringComparison.OrdinalIgnoreCase))
                hasReversal = true;
        }
        ticketReader.Close();

        if (!hasReversal)
        {
            Execute("ALTER TABLE Tickets ADD COLUMN HasReversal INTEGER NOT NULL DEFAULT 0");
            Execute(@"UPDATE Tickets SET HasReversal=1 WHERE EXISTS (
                SELECT 1 FROM TicketEvidences e WHERE e.TicketId=Tickets.Id
                AND (e.MatchedLine LIKE '%(%'))");
        }

        using var daily = _connection.CreateCommand();
        daily.CommandText = "PRAGMA table_info(Tickets)";
        using var dailyReader = daily.ExecuteReader();
        var hasDailyNumber = false;
        while (dailyReader.Read())
        {
            if (string.Equals(dailyReader.GetString(1), "DailyNumber", StringComparison.OrdinalIgnoreCase))
                hasDailyNumber = true;
        }
        dailyReader.Close();

        if (!hasDailyNumber)
        {
            Execute("ALTER TABLE Tickets ADD COLUMN DailyNumber INTEGER NOT NULL DEFAULT 0");
            Execute(@"UPDATE Tickets SET DailyNumber = (
                SELECT COUNT(1) FROM Tickets t2
                WHERE date(t2.SubmittedAtUtc) = date(Tickets.SubmittedAtUtc)
                  AND t2.Id <= Tickets.Id) WHERE DailyNumber = 0");
        }

        using var accountName = _connection.CreateCommand();
        accountName.CommandText = "PRAGMA table_info(Tickets)";
        using var accountNameReader = accountName.ExecuteReader();
        var hasAccountName = false;
        while (accountNameReader.Read())
        {
            if (string.Equals(accountNameReader.GetString(1), "AccountName", StringComparison.OrdinalIgnoreCase))
                hasAccountName = true;
        }
        accountNameReader.Close();
        if (!hasAccountName)
            Execute("ALTER TABLE Tickets ADD COLUMN AccountName TEXT NOT NULL DEFAULT ''");

        using var sheetSent = _connection.CreateCommand();
        sheetSent.CommandText = "PRAGMA table_info(Tickets)";
        using var sheetSentReader = sheetSent.ExecuteReader();
        var hasSheetSent = false;
        while (sheetSentReader.Read())
        {
            if (string.Equals(sheetSentReader.GetString(1), "SheetSent", StringComparison.OrdinalIgnoreCase))
                hasSheetSent = true;
        }
        sheetSentReader.Close();
        if (!hasSheetSent)
            Execute("ALTER TABLE Tickets ADD COLUMN SheetSent INTEGER NOT NULL DEFAULT 0");

        if (!HasColumn("Tickets", "SheetRow"))
            Execute("ALTER TABLE Tickets ADD COLUMN SheetRow INTEGER NOT NULL DEFAULT 0");
        if (!HasColumn("Tickets", "SheetYear"))
            Execute("ALTER TABLE Tickets ADD COLUMN SheetYear INTEGER NOT NULL DEFAULT 0");
        if (!HasColumn("Tickets", "SheetDirty"))
            Execute("ALTER TABLE Tickets ADD COLUMN SheetDirty INTEGER NOT NULL DEFAULT 0");
        if (!HasColumn("Tickets", "Amount"))
            Execute("ALTER TABLE Tickets ADD COLUMN Amount TEXT");
        if (!HasColumn("Tickets", "Remarks"))
            Execute("ALTER TABLE Tickets ADD COLUMN Remarks TEXT NOT NULL DEFAULT ''");
        if (!HasColumn("Tickets", "BssAmount"))
            Execute("ALTER TABLE Tickets ADD COLUMN BssAmount TEXT");
        if (!HasColumn("Tickets", "BssTrace"))
            Execute("ALTER TABLE Tickets ADD COLUMN BssTrace TEXT");
        if (!HasColumn("Tickets", "BssProcessed"))
            Execute("ALTER TABLE Tickets ADD COLUMN BssProcessed INTEGER NOT NULL DEFAULT 0");
        if (!HasColumn("Tickets", "BssProcessedAtUtc"))
            Execute("ALTER TABLE Tickets ADD COLUMN BssProcessedAtUtc TEXT");
        if (!HasColumn("Tickets", "MerchantName"))
            Execute("ALTER TABLE Tickets ADD COLUMN MerchantName TEXT NOT NULL DEFAULT ''");
        if (!HasColumn("Tickets", "BssScreenshot"))
            Execute("ALTER TABLE Tickets ADD COLUMN BssScreenshot TEXT");
    }

    private void Execute(string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// One-time correction: renumber every ticket by its local submission day.
    /// Earlier versions counted UTC-window strings, which mis-bucketed tickets
    /// written with a +08:00 offset and produced duplicate daily numbers.
    /// </summary>
    private void EnsureDailyNumbers()
    {
        using (var check = _connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(1) FROM sqlite_master WHERE Type='table' AND Name='TicketMeta'";
            if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                Execute("CREATE TABLE TicketMeta (Key TEXT PRIMARY KEY, Value TEXT NOT NULL)");

            check.CommandText = "SELECT COUNT(1) FROM TicketMeta WHERE Key='DailyNumberV2'";
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) return;
        }

        var rows = new List<(long Id, string Submitted)>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, SubmittedAtUtc FROM Tickets ORDER BY Id";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                rows.Add((reader.GetInt64(0), reader.IsDBNull(1) ? "" : reader.GetString(1)));
        }

        var counts = new Dictionary<DateTime, int>();
        foreach (var (id, submitted) in rows)
        {
            if (!DateTimeOffset.TryParse(submitted, out var instant)) continue;
            var day = instant.ToLocalTime().Date;
            counts.TryGetValue(day, out var number);
            number++;
            counts[day] = number;

            using var update = _connection.CreateCommand();
            update.CommandText = "UPDATE Tickets SET DailyNumber=@N WHERE Id=@Id";
            Add(update, "@N", number);
            Add(update, "@Id", id);
            update.ExecuteNonQuery();
        }

        Execute("INSERT OR IGNORE INTO TicketMeta (Key, Value) VALUES ('DailyNumberV2','1')");
    }

    /// <summary>
    /// One-time correction: report rows with masked cards used to be parsed as
    /// a short prefix, which could become the ticket's card number. Re-run
    /// reconciliation from the stored evidence and flag sent rows for update.
    /// </summary>
    private void EnsureIdentifiers()
    {
        using (var check = _connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(1) FROM TicketMeta WHERE Key='IdentifiersV2'";
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) return;
        }

        var tickets = new List<TicketRecord>();
        using (var list = _connection.CreateCommand())
        {
            list.CommandText = "SELECT * FROM Tickets ORDER BY Id";
            using var reader = list.ExecuteReader();
            while (reader.Read()) tickets.Add(Read(reader));
        }

        foreach (var ticket in tickets)
        {
            var evidences = new List<TicketEvidence>();
            using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText = @"SELECT * FROM TicketEvidences WHERE TicketId=@Id
                                    ORDER BY IsPrimary DESC, LineNumber";
                Add(cmd, "@Id", ticket.Id);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    evidences.Add(new TicketEvidence
                    {
                        MatchedLine = Str(reader, "MatchedLine"),
                        IsPrimary = reader.GetInt32(reader.GetOrdinal("IsPrimary")) == 1
                    });
                }
            }

            if (evidences.Count == 0 && string.IsNullOrWhiteSpace(ticket.MatchedLine)) continue;
            ticket.Evidences = evidences;

            var oldCard = ticket.CardEntered;
            var oldAccount = ticket.AccountEntered;
            ComplaintSheetRow.ReconcileIdentifiers(ticket);
            if (ticket.CardEntered == oldCard && ticket.AccountEntered == oldAccount) continue;

            using var update = _connection.CreateCommand();
            update.CommandText = @"UPDATE Tickets SET
                    CardEntered=@Card, CardNormalized=@CardN,
                    AccountEntered=@Account, AccountNormalized=@AccountN,
                    SheetDirty=CASE WHEN SheetSent=1 THEN 1 ELSE SheetDirty END
                    WHERE Id=@Id";
            Add(update, "@Card", ticket.CardEntered);
            Add(update, "@CardN", ticket.CardNormalized);
            Add(update, "@Account", ticket.AccountEntered);
            Add(update, "@AccountN", ticket.AccountNormalized);
            Add(update, "@Id", ticket.Id);
            update.ExecuteNonQuery();
        }

        Execute("INSERT OR IGNORE INTO TicketMeta (Key, Value) VALUES ('IdentifiersV2','1')");
    }

    private bool HasColumn(string table, string column)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table})";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static void Add(SqliteCommand cmd, string name, object? value) =>
        cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);

    private static string Str(SqliteDataReader r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? "" : r.GetString(i);
    }

    private static string? NullableStr(SqliteDataReader r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetString(i);
    }

    private static DateTime ReadDate(SqliteDataReader r, string name) =>
        DateTime.TryParse(Str(r, name), out var d) ? d : default;

    private static TicketRecord Read(SqliteDataReader r)
    {
        Enum.TryParse<TicketStatus>(Str(r, "Status"), out var status);
        Enum.TryParse<MatchBasis>(Str(r, "MatchBasis"), out var basis);
        Enum.TryParse<Confidence>(Str(r, "Confidence"), out var confidence);

        return new TicketRecord
        {
            Id = r.GetInt64(r.GetOrdinal("Id")),
            BatchId = Str(r, "BatchId"),
            SubmittedAtUtc = ReadDate(r, "SubmittedAtUtc"),
            CardEntered = Str(r, "CardEntered"),
            CardNormalized = Str(r, "CardNormalized"),
            AccountEntered = Str(r, "AccountEntered"),
            AccountNormalized = Str(r, "AccountNormalized"),
            TraceEntered = Str(r, "TraceEntered"),
            TraceNormalized = Str(r, "TraceNormalized"),
            TransactionDate = ReadDate(r, "TransactionDate"),
            Status = status,
            MatchBasis = basis,
            Confidence = confidence,
            ReviewReason = Str(r, "ReviewReason"),
            MatchedLine = NullableStr(r, "MatchedLine"),
            HeaderLine = NullableStr(r, "HeaderLine"),
            ContextBefore = NullableStr(r, "ContextBefore"),
            ContextAfter = NullableStr(r, "ContextAfter"),
            LineNumber = r.GetInt32(r.GetOrdinal("LineNumber")),
            SourceArchive = NullableStr(r, "SourceArchive"),
            SourceEntry = NullableStr(r, "SourceEntry"),
            EntryHash = NullableStr(r, "EntryHash"),
            VerifiedAtUtc = DateTime.TryParse(Str(r, "VerifiedAtUtc"), out var v) ? v : null,
            FailureReason = NullableStr(r, "FailureReason"),
            SearchedScopes = Str(r, "SearchedScopes"),
            HasReversal = r.GetInt32(r.GetOrdinal("HasReversal")) == 1,
            DailyNumber = r.GetInt32(r.GetOrdinal("DailyNumber")),
            AccountName = Str(r, "AccountName"),
            MerchantName = Str(r, "MerchantName"),
            SheetSent = r.GetInt32(r.GetOrdinal("SheetSent")) == 1,
            SheetRow = r.GetInt32(r.GetOrdinal("SheetRow")),
            SheetYear = r.GetInt32(r.GetOrdinal("SheetYear")),
            SheetDirty = r.GetInt32(r.GetOrdinal("SheetDirty")) == 1,
            Amount = decimal.TryParse(Str(r, "Amount"), NumberStyles.Number,
                CultureInfo.InvariantCulture, out var amount) ? amount : null,
            Remarks = Str(r, "Remarks"),
            BssAmount = decimal.TryParse(Str(r, "BssAmount"), NumberStyles.Number,
                CultureInfo.InvariantCulture, out var bssAmount) ? bssAmount : null,
            BssTrace = NullableStr(r, "BssTrace"),
            BssProcessed = r.GetInt32(r.GetOrdinal("BssProcessed")) == 1,
            BssProcessedAtUtc = DateTime.TryParse(Str(r, "BssProcessedAtUtc"), out var processedAt)
                ? processedAt : null,
            BssScreenshot = NullableStr(r, "BssScreenshot")
        };
    }

    private static void WriteParams(SqliteCommand cmd, TicketRecord t)
    {
        Add(cmd, "@BatchId", t.BatchId);
        Add(cmd, "@SubmittedAtUtc", t.SubmittedAtUtc.ToString("O"));
        Add(cmd, "@CardEntered", t.CardEntered);
        Add(cmd, "@CardNormalized", t.CardNormalized);
        Add(cmd, "@AccountEntered", t.AccountEntered);
        Add(cmd, "@AccountNormalized", t.AccountNormalized);
        Add(cmd, "@TraceEntered", t.TraceEntered);
        Add(cmd, "@TraceNormalized", t.TraceNormalized);
        Add(cmd, "@TransactionDate", t.TransactionDate.ToString("yyyy-MM-dd"));
        Add(cmd, "@Status", t.Status.ToString());
        Add(cmd, "@MatchBasis", t.MatchBasis.ToString());
        Add(cmd, "@Confidence", t.Confidence.ToString());
        Add(cmd, "@ReviewReason", t.ReviewReason);
        Add(cmd, "@MatchedLine", t.MatchedLine);
        Add(cmd, "@HeaderLine", t.HeaderLine);
        Add(cmd, "@ContextBefore", t.ContextBefore);
        Add(cmd, "@ContextAfter", t.ContextAfter);
        Add(cmd, "@LineNumber", t.LineNumber);
        Add(cmd, "@SourceArchive", t.SourceArchive);
        Add(cmd, "@SourceEntry", t.SourceEntry);
        Add(cmd, "@EntryHash", t.EntryHash);
        Add(cmd, "@VerifiedAtUtc", t.VerifiedAtUtc?.ToString("O"));
        Add(cmd, "@FailureReason", t.FailureReason);
        Add(cmd, "@SearchedScopes", t.SearchedScopes);
        Add(cmd, "@HasReversal", t.HasReversal ? 1 : 0);
        Add(cmd, "@DailyNumber", t.DailyNumber);
        Add(cmd, "@AccountName", t.AccountName);
        Add(cmd, "@MerchantName", t.MerchantName);
        Add(cmd, "@SheetSent", t.SheetSent ? 1 : 0);
        Add(cmd, "@SheetRow", t.SheetRow);
        Add(cmd, "@SheetYear", t.SheetYear);
        Add(cmd, "@SheetDirty", t.SheetDirty ? 1 : 0);
        Add(cmd, "@Amount", t.Amount?.ToString(CultureInfo.InvariantCulture));
        Add(cmd, "@Remarks", t.Remarks);
        Add(cmd, "@BssAmount", t.BssAmount?.ToString(CultureInfo.InvariantCulture));
        Add(cmd, "@BssTrace", t.BssTrace);
        Add(cmd, "@BssProcessed", t.BssProcessed ? 1 : 0);
        Add(cmd, "@BssProcessedAtUtc", t.BssProcessedAtUtc?.ToString("O"));
    }

    private const string Columns = @"BatchId, SubmittedAtUtc, CardEntered, CardNormalized,
        AccountEntered, AccountNormalized, TraceEntered, TraceNormalized, TransactionDate,
        Status, MatchBasis, Confidence, ReviewReason, MatchedLine, HeaderLine, ContextBefore,
        ContextAfter, LineNumber, SourceArchive, SourceEntry, EntryHash, VerifiedAtUtc,
        FailureReason, SearchedScopes, HasReversal, DailyNumber, AccountName, MerchantName,
        SheetSent, SheetRow, SheetYear, SheetDirty, Amount, Remarks, BssAmount, BssTrace,
        BssProcessed, BssProcessedAtUtc";

    private const string SetColumns = @"BatchId=@BatchId, SubmittedAtUtc=@SubmittedAtUtc,
        CardEntered=@CardEntered, CardNormalized=@CardNormalized,
        AccountEntered=@AccountEntered, AccountNormalized=@AccountNormalized,
        TraceEntered=@TraceEntered, TraceNormalized=@TraceNormalized,
        TransactionDate=@TransactionDate, Status=@Status, MatchBasis=@MatchBasis,
        Confidence=@Confidence, ReviewReason=@ReviewReason, MatchedLine=@MatchedLine,
        HeaderLine=@HeaderLine, ContextBefore=@ContextBefore, ContextAfter=@ContextAfter,
        LineNumber=@LineNumber, SourceArchive=@SourceArchive, SourceEntry=@SourceEntry,
        EntryHash=@EntryHash, VerifiedAtUtc=@VerifiedAtUtc, FailureReason=@FailureReason,
        SearchedScopes=@SearchedScopes, HasReversal=@HasReversal, DailyNumber=@DailyNumber,
        AccountName=@AccountName, MerchantName=@MerchantName, SheetSent=@SheetSent,
        SheetRow=@SheetRow, SheetYear=@SheetYear, SheetDirty=@SheetDirty, Amount=@Amount,
        Remarks=@Remarks, BssAmount=@BssAmount, BssTrace=@BssTrace,
        BssProcessed=@BssProcessed, BssProcessedAtUtc=@BssProcessedAtUtc";

    public Task<long> InsertAsync(TicketRecord ticket) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = $"INSERT INTO Tickets ({Columns}) VALUES (@BatchId, @SubmittedAtUtc, " +
                "@CardEntered, @CardNormalized, @AccountEntered, @AccountNormalized, " +
                "@TraceEntered, @TraceNormalized, @TransactionDate, @Status, @MatchBasis, " +
                "@Confidence, @ReviewReason, @MatchedLine, @HeaderLine, @ContextBefore, " +
                "@ContextAfter, @LineNumber, @SourceArchive, @SourceEntry, @EntryHash, " +
                "@VerifiedAtUtc, @FailureReason, @SearchedScopes, @HasReversal, @DailyNumber, " +
                "@AccountName, @MerchantName, @SheetSent, @SheetRow, @SheetYear, @SheetDirty, @Amount, " +
                "@Remarks, @BssAmount, @BssTrace, @BssProcessed, @BssProcessedAtUtc);" +
                "SELECT last_insert_rowid();";
            WriteParams(cmd, ticket);
            var id = Convert.ToInt64(cmd.ExecuteScalar());
            ticket.Id = id;
            AddEvent(id, "Ticket submitted");
            return id;
        }
    });

    public Task UpdateAsync(TicketRecord ticket) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = $"UPDATE Tickets SET {SetColumns} WHERE Id=@Id";
            WriteParams(cmd, ticket);
            Add(cmd, "@Id", ticket.Id);
            cmd.ExecuteNonQuery();
            AddEvent(ticket.Id, $"Updated: {ticket.Status}");
        }
    });

    /// <summary>Marks a ticket as successfully written to the complaint sheet.</summary>
    public Task MarkSheetSentAsync(long id) => MarkSheetSentAsync(id, 0, 0);

    /// <summary>Records the exact sheet row and year that received this ticket.</summary>
    public Task MarkSheetSentAsync(long id, int row, int year) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE Tickets SET SheetSent=1, SheetRow=@Row, SheetYear=@Year, SheetDirty=0 WHERE Id=@Id";
            Add(cmd, "@Id", id);
            Add(cmd, "@Row", row);
            Add(cmd, "@Year", year);
            cmd.ExecuteNonQuery();
            AddEvent(id, $"Complaint sheet row {row} sent ({year})");
        }
    });

    /// <summary>
    /// Records a BSS classification and, for NotFound tickets, the overlay-supplied
    /// lookup fields. Updates only those columns so concurrent processed/sheet flags
    /// are never overwritten; flags an already-sent row for an in-place sheet update.
    /// </summary>
    public Task SetBssClassificationAsync(
        long id, string remarks, decimal? bssAmount, string? bssTrace, BssFieldEdit? fields,
        bool hasReversal = false) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            var bssAmountText = bssAmount > 0m
                ? bssAmount.Value.ToString(CultureInfo.InvariantCulture) : null;
            var bssTraceText = string.IsNullOrWhiteSpace(bssTrace) ? null : bssTrace.Trim();
            var bssTraceDigits = bssTraceText == null ? null : IdentifierNormalizer.DigitsOnly(bssTraceText);
            if (string.IsNullOrEmpty(bssTraceDigits)) { bssTraceText = null; bssTraceDigits = null; }
            var sql = "UPDATE Tickets SET Remarks=@Remarks, " +
                      "BssAmount=COALESCE(@BssAmount,BssAmount), BssTrace=COALESCE(@BssTrace,BssTrace), " +
                      "Amount=COALESCE(@BssAmountAbs,Amount), " +
                      "TraceEntered=COALESCE(@BssTrace,TraceEntered), " +
                      "TraceNormalized=COALESCE(@BssTraceDigits,TraceNormalized), " +
                      "HasReversal=@HasReversal, " +
                      "SheetDirty=CASE WHEN SheetSent=1 THEN 1 ELSE SheetDirty END";
            if (fields != null)
            {
                sql += @", TransactionDate=COALESCE(@TransactionDate, TransactionDate),
                          CardEntered=@CardEntered, CardNormalized=@CardNormalized,
                          AccountEntered=@AccountEntered, AccountNormalized=@AccountNormalized,
                          TraceEntered=@TraceEntered, TraceNormalized=@TraceNormalized,
                          Amount=COALESCE(@Amount, Amount)";
            }
            sql += " WHERE Id=@Id";
            cmd.CommandText = sql;
            Add(cmd, "@Id", id);
            Add(cmd, "@Remarks", remarks);
            Add(cmd, "@BssAmount", bssAmountText);
            Add(cmd, "@BssAmountAbs", bssAmountText);
            Add(cmd, "@BssTrace", bssTraceText);
            Add(cmd, "@BssTraceDigits", bssTraceDigits);
            Add(cmd, "@HasReversal", hasReversal ? 1 : 0);
            if (fields != null)
            {
                var card = fields.Card?.Trim() ?? "";
                var account = fields.Account?.Trim() ?? "";
                var trace = fields.Trace?.Trim() ?? "";
                Add(cmd, "@TransactionDate", DateTime.TryParse(fields.Date, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed) ? parsed.Date.ToString("yyyy-MM-dd") : null);
                Add(cmd, "@CardEntered", card);
                Add(cmd, "@CardNormalized", IdentifierNormalizer.DigitsOnly(card));
                Add(cmd, "@AccountEntered", account);
                Add(cmd, "@AccountNormalized", IdentifierNormalizer.DigitsOnly(account));
                Add(cmd, "@TraceEntered", trace);
                Add(cmd, "@TraceNormalized", IdentifierNormalizer.DigitsOnly(trace));
                Add(cmd, "@Amount", bssAmount.HasValue
                    ? Math.Abs(bssAmount.Value).ToString(CultureInfo.InvariantCulture) : null);
            }
            cmd.ExecuteNonQuery();
            AddEvent(id, $"BSS classification: {remarks}");
        }
    });

    /// <summary>Marks (or clears) a ticket as processed after BSS comparison.</summary>
    public Task SetBssProcessedAsync(long id, bool processed) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE Tickets SET BssProcessed=@Processed, " +
                              "BssProcessedAtUtc=@ProcessedAt WHERE Id=@Id";
            Add(cmd, "@Id", id);
            Add(cmd, "@Processed", processed ? 1 : 0);
            Add(cmd, "@ProcessedAt", processed ? DateTime.UtcNow.ToString("O") : null);
            cmd.ExecuteNonQuery();
            AddEvent(id, processed ? "BSS comparison processed" : "BSS processed flag cleared");
        }
    });

    /// <summary>Records the uploaded BSS screenshot filename for a ticket.</summary>
    public Task<bool> SetBssScreenshotAsync(long id, string fileName) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE Tickets SET BssScreenshot=@File WHERE Id=@Id";
            Add(cmd, "@Id", id);
            Add(cmd, "@File", fileName);
            return cmd.ExecuteNonQuery() > 0;
        }
    });

    /// <summary>Flags a ticket whose sheet row must be updated again.</summary>
    public Task MarkSheetDirtyAsync(long id) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE Tickets SET SheetDirty=1 WHERE Id=@Id";
            Add(cmd, "@Id", id);
            cmd.ExecuteNonQuery();
        }
    });

    /// <summary>Tickets waiting for a sheet row retry after a failed update.</summary>
    public Task<List<TicketRecord>> ListDirtyAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM Tickets WHERE SheetDirty=1 ORDER BY Id";
            using var r = cmd.ExecuteReader();
            var list = new List<TicketRecord>();
            while (r.Read()) list.Add(Read(r));
            return list;
        }
    });

    public Task<List<TicketRecord>> ListAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM Tickets ORDER BY SubmittedAtUtc DESC, Id DESC LIMIT 5000";
            using var r = cmd.ExecuteReader();
            var list = new List<TicketRecord>();
            while (r.Read()) list.Add(Read(r));
            return list;
        }
    });

    public Task<TicketRecord?> GetAsync(long id) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM Tickets WHERE Id=@Id";
            Add(cmd, "@Id", id);
            using var r = cmd.ExecuteReader();
            return r.Read() ? Read(r) : null;
        }
    });

    public Task DeleteAsync(long id) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Tickets WHERE Id=@Id; DELETE FROM TicketEvents WHERE TicketId=@Id; DELETE FROM TicketEvidences WHERE TicketId=@Id;";
            Add(cmd, "@Id", id);
            cmd.ExecuteNonQuery();
        }
    });

    public Task ReplaceEvidencesAsync(long ticketId, IEnumerable<TicketEvidence> evidences) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "DELETE FROM TicketEvidences WHERE TicketId=@Id";
            Add(cmd, "@Id", ticketId);
            cmd.ExecuteNonQuery();

            foreach (var e in evidences)
            {
                using var insert = _connection.CreateCommand();
                insert.CommandText = @"INSERT INTO TicketEvidences
                    (TicketId, LineNumber, MatchedLine, HeaderLine, ContextBefore, ContextAfter,
                     SourceArchive, SourceEntry, EntryHash, Kind, ReviewReason, IsPrimary, IsDefault)
                    VALUES (@TicketId, @LineNumber, @MatchedLine, @HeaderLine, @ContextBefore,
                            @ContextAfter, @SourceArchive, @SourceEntry, @EntryHash,
                            @Kind, @ReviewReason, @IsPrimary, @IsDefault)";
                Add(insert, "@TicketId", ticketId);
                Add(insert, "@LineNumber", e.LineNumber);
                Add(insert, "@MatchedLine", e.MatchedLine);
                Add(insert, "@HeaderLine", e.HeaderLine);
                Add(insert, "@ContextBefore", e.ContextBefore);
                Add(insert, "@ContextAfter", e.ContextAfter);
                Add(insert, "@SourceArchive", e.SourceArchive);
                Add(insert, "@SourceEntry", e.SourceEntry);
                Add(insert, "@EntryHash", e.EntryHash);
                Add(insert, "@Kind", e.Kind);
                Add(insert, "@ReviewReason", e.ReviewReason);
                Add(insert, "@IsPrimary", e.IsPrimary ? 1 : 0);
                Add(insert, "@IsDefault", e.IsDefault ? 1 : 0);
                insert.ExecuteNonQuery();
            }
        }
    });

    public Task<List<TicketEvidence>> GetEvidencesAsync(long ticketId) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = @"SELECT * FROM TicketEvidences WHERE TicketId=@Id
                                ORDER BY IsPrimary DESC, LineNumber";
            Add(cmd, "@Id", ticketId);
            using var r = cmd.ExecuteReader();
            var list = new List<TicketEvidence>();
            while (r.Read())
            {
                list.Add(new TicketEvidence
                {
                    LineNumber = r.GetInt32(r.GetOrdinal("LineNumber")),
                    MatchedLine = Str(r, "MatchedLine"),
                    HeaderLine = Str(r, "HeaderLine"),
                    ContextBefore = Str(r, "ContextBefore"),
                    ContextAfter = Str(r, "ContextAfter"),
                    SourceArchive = Str(r, "SourceArchive"),
                    SourceEntry = Str(r, "SourceEntry"),
                    EntryHash = Str(r, "EntryHash"),
                    Kind = Str(r, "Kind"),
                    ReviewReason = Str(r, "ReviewReason"),
                    IsPrimary = r.GetInt32(r.GetOrdinal("IsPrimary")) == 1,
                    IsDefault = r.GetInt32(r.GetOrdinal("IsDefault")) == 1
                });
            }
            return list;
        }
    });

    /// <summary>All stored evidence rows grouped by ticket, in one query.</summary>
    public Task<Dictionary<long, List<TicketEvidence>>> GetEvidencesByTicketsAsync() => Task.Run(() =>
    {
        var result = new Dictionary<long, List<TicketEvidence>>();
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM TicketEvidences ORDER BY TicketId, IsPrimary DESC, LineNumber";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(r.GetOrdinal("TicketId"));
                if (!result.TryGetValue(id, out var list))
                {
                    list = new List<TicketEvidence>();
                    result[id] = list;
                }
                list.Add(new TicketEvidence
                {
                    LineNumber = r.GetInt32(r.GetOrdinal("LineNumber")),
                    MatchedLine = Str(r, "MatchedLine"),
                    HeaderLine = Str(r, "HeaderLine"),
                    ContextBefore = Str(r, "ContextBefore"),
                    ContextAfter = Str(r, "ContextAfter"),
                    SourceArchive = Str(r, "SourceArchive"),
                    SourceEntry = Str(r, "SourceEntry"),
                    EntryHash = Str(r, "EntryHash"),
                    Kind = Str(r, "Kind"),
                    ReviewReason = Str(r, "ReviewReason"),
                    IsPrimary = r.GetInt32(r.GetOrdinal("IsPrimary")) == 1,
                    IsDefault = r.GetInt32(r.GetOrdinal("IsDefault")) == 1
                });
            }
        }
        return result;
    });

    public Task<bool> ExistsDuplicateAsync(string card, string account, string date, string trace) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = @"SELECT COUNT(1) FROM Tickets
                WHERE CardNormalized=@Card AND AccountNormalized=@Account
                  AND TransactionDate=@Date AND TraceNormalized=@Trace";
            Add(cmd, "@Card", card);
            Add(cmd, "@Account", account);
            Add(cmd, "@Date", date);
            Add(cmd, "@Trace", trace);
            return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
        }
    });

    public Task<List<TicketRecord>> ListPendingAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM Tickets WHERE Status='Pending' ORDER BY SubmittedAtUtc, Id";
            using var r = cmd.ExecuteReader();
            var list = new List<TicketRecord>();
            while (r.Read()) list.Add(Read(r));
            return list;
        }
    });

    /// <summary>Next ticket number for the current local day (resets at midnight).</summary>
    public Task<int> NextDailyNumberAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            var today = DateTime.Today;
            var from = today.ToUniversalTime();
            var to = today.AddDays(1).ToUniversalTime();

            using var cmd = _connection.CreateCommand();
            // datetime() parses the stored +08:00 offsets; raw string comparison
            // against Z-formatted bounds mis-bucketed tickets near midnight.
            cmd.CommandText = @"SELECT COUNT(1) FROM Tickets
                                WHERE datetime(SubmittedAtUtc) >= @From
                                  AND datetime(SubmittedAtUtc) < @To";
            Add(cmd, "@From", from.ToString("yyyy-MM-dd HH:mm:ss"));
            Add(cmd, "@To", to.ToString("yyyy-MM-dd HH:mm:ss"));
            return Convert.ToInt32(cmd.ExecuteScalar()) + 1;
        }
    });

    /// <summary>Removes every ticket, its evidence and audit rows; resets ID sequences.</summary>
    public Task ClearAllAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            Execute(@"DELETE FROM TicketEvidences;
                      DELETE FROM TicketEvents;
                      DELETE FROM Tickets;
                      DELETE FROM sqlite_sequence WHERE name IN ('Tickets','TicketEvents','TicketEvidences');");
        }
    });

    public Task<int> CountAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(1) FROM Tickets";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    });

    public Task<int> UnprocessedCountAsync(bool includeNotFound = false) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = includeNotFound
                ? "SELECT COUNT(1) FROM Tickets WHERE BssProcessed=0"
                : "SELECT COUNT(1) FROM Tickets WHERE BssProcessed=0 AND Status <> 'NotFound'";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    });

    public Task<int> ProcessedCountAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(1) FROM Tickets WHERE BssProcessed=1";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    });

    public Task<Dictionary<string, int>> StatusCountsAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT Status, COUNT(1) FROM Tickets GROUP BY Status";
            using var r = cmd.ExecuteReader();
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            while (r.Read()) result[r.GetString(0)] = r.GetInt32(1);
            return result;
        }
    });

    /// <summary>Inserts one email submission; returns false when Message-Id was already seen.</summary>
    public Task<bool> InsertEmailSubmissionAsync(EmailSubmissionRecord record) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = @"INSERT OR IGNORE INTO EmailSubmissions (
                MessageId, Sender, Subject, ReceivedUtc, BodyText, BodyHash, Status,
                MerchantName, DerivedJson, ParseWarning, ReviewNote, ReviewedAtUtc,
                TicketId, ReplySentUtc, ReplyTemplate, ReplyMessageId, ReplyTo,
                CreatedUtc, UpdatedUtc) VALUES (
                @MessageId, @Sender, @Subject, @ReceivedUtc, @BodyText, @BodyHash, @Status,
                @MerchantName, @DerivedJson, @ParseWarning, @ReviewNote, @ReviewedAtUtc,
                @TicketId, @ReplySentUtc, @ReplyTemplate, @ReplyMessageId, @ReplyTo,
                @CreatedUtc, @UpdatedUtc)";
            Add(cmd, "@MessageId", record.MessageId);
            Add(cmd, "@Sender", record.Sender);
            Add(cmd, "@Subject", record.Subject);
            Add(cmd, "@ReceivedUtc", record.ReceivedUtc?.ToString("O"));
            Add(cmd, "@BodyText", record.BodyText);
            Add(cmd, "@BodyHash", record.BodyHash);
            Add(cmd, "@Status", record.Status);
            Add(cmd, "@MerchantName", record.MerchantName);
            Add(cmd, "@DerivedJson", record.DerivedJson);
            Add(cmd, "@ParseWarning", record.ParseWarning);
            Add(cmd, "@ReviewNote", record.ReviewNote);
            Add(cmd, "@ReviewedAtUtc", record.ReviewedAtUtc?.ToString("O"));
            Add(cmd, "@TicketId", record.TicketId);
            Add(cmd, "@ReplySentUtc", record.ReplySentUtc?.ToString("O"));
            Add(cmd, "@ReplyTemplate", record.ReplyTemplate);
            Add(cmd, "@ReplyMessageId", record.ReplyMessageId);
            Add(cmd, "@ReplyTo", record.ReplyTo);
            Add(cmd, "@CreatedUtc", record.CreatedUtc.ToString("O"));
            Add(cmd, "@UpdatedUtc", record.UpdatedUtc.ToString("O"));
            return cmd.ExecuteNonQuery() > 0;
        }
    });

    public Task<EmailSubmissionRecord?> GetEmailSubmissionAsync(string messageId) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM EmailSubmissions WHERE MessageId=@MessageId";
            Add(cmd, "@MessageId", messageId);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadEmailSubmission(r) : null;
        }
    });

    public Task InsertEmailAttachmentAsync(EmailAttachmentRecord record) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = @"INSERT INTO EmailAttachments
                (MessageId, FileName, ContentType, Bytes, StoredPath, Sha256, IsImage)
                VALUES (@MessageId, @FileName, @ContentType, @Bytes, @StoredPath, @Sha256, @IsImage)";
            Add(cmd, "@MessageId", record.MessageId);
            Add(cmd, "@FileName", record.FileName);
            Add(cmd, "@ContentType", record.ContentType);
            Add(cmd, "@Bytes", record.Bytes);
            Add(cmd, "@StoredPath", record.StoredPath);
            Add(cmd, "@Sha256", record.Sha256);
            Add(cmd, "@IsImage", record.IsImage ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    });

    public Task<List<EmailAttachmentRecord>> ListEmailAttachmentsAsync(string messageId) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM EmailAttachments WHERE MessageId=@MessageId ORDER BY Id";
            Add(cmd, "@MessageId", messageId);
            using var r = cmd.ExecuteReader();
            var list = new List<EmailAttachmentRecord>();
            while (r.Read())
            {
                list.Add(new EmailAttachmentRecord
                {
                    Id = r.GetInt64(r.GetOrdinal("Id")),
                    MessageId = Str(r, "MessageId"),
                    FileName = Str(r, "FileName"),
                    ContentType = Str(r, "ContentType"),
                    Bytes = r.GetInt64(r.GetOrdinal("Bytes")),
                    StoredPath = Str(r, "StoredPath"),
                    Sha256 = Str(r, "Sha256"),
                    IsImage = r.GetInt32(r.GetOrdinal("IsImage")) == 1
                });
            }
            return list;
        }
    });

    public Task<bool> HasEmailSubmissionAsync(string messageId) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(1) FROM EmailSubmissions WHERE MessageId=@MessageId";
            Add(cmd, "@MessageId", messageId);
            return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
        }
    });

    /// <summary>Commits the submission and its attachment metadata atomically.</summary>
    public Task<bool> SaveEmailSubmissionWithAttachmentsAsync(
        EmailSubmissionRecord submission, IReadOnlyList<EmailAttachmentRecord> attachments) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var tx = _connection.BeginTransaction();
            using (var cmd = _connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = @"INSERT OR IGNORE INTO EmailSubmissions (
                    MessageId, Sender, Subject, ReceivedUtc, BodyText, BodyHash, Status,
                    MerchantName, DerivedJson, ParseWarning, ReviewNote, ReviewedAtUtc,
                    TicketId, ReplySentUtc, ReplyTemplate, ReplyMessageId, ReplyTo,
                    CreatedUtc, UpdatedUtc) VALUES (
                    @MessageId, @Sender, @Subject, @ReceivedUtc, @BodyText, @BodyHash, @Status,
                    @MerchantName, @DerivedJson, @ParseWarning, @ReviewNote, @ReviewedAtUtc,
                    @TicketId, @ReplySentUtc, @ReplyTemplate, @ReplyMessageId, @ReplyTo,
                    @CreatedUtc, @UpdatedUtc)";
                Add(cmd, "@MessageId", submission.MessageId);
                Add(cmd, "@Sender", submission.Sender);
                Add(cmd, "@Subject", submission.Subject);
                Add(cmd, "@ReceivedUtc", submission.ReceivedUtc?.ToString("O"));
                Add(cmd, "@BodyText", submission.BodyText);
                Add(cmd, "@BodyHash", submission.BodyHash);
                Add(cmd, "@Status", submission.Status);
                Add(cmd, "@MerchantName", submission.MerchantName);
                Add(cmd, "@DerivedJson", submission.DerivedJson);
                Add(cmd, "@ParseWarning", submission.ParseWarning);
                Add(cmd, "@ReviewNote", submission.ReviewNote);
                Add(cmd, "@ReviewedAtUtc", submission.ReviewedAtUtc?.ToString("O"));
                Add(cmd, "@TicketId", submission.TicketId);
                Add(cmd, "@ReplySentUtc", submission.ReplySentUtc?.ToString("O"));
                Add(cmd, "@ReplyTemplate", submission.ReplyTemplate);
                Add(cmd, "@ReplyMessageId", submission.ReplyMessageId);
                Add(cmd, "@ReplyTo", submission.ReplyTo);
                Add(cmd, "@CreatedUtc", submission.CreatedUtc.ToString("O"));
                Add(cmd, "@UpdatedUtc", submission.UpdatedUtc.ToString("O"));
                if (cmd.ExecuteNonQuery() == 0)
                {
                    tx.Rollback();
                    return false;
                }
            }

            foreach (var a in attachments)
            {
                using var insert = _connection.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = @"INSERT INTO EmailAttachments
                    (MessageId, FileName, ContentType, Bytes, StoredPath, Sha256, IsImage)
                    VALUES (@MessageId, @FileName, @ContentType, @Bytes, @StoredPath, @Sha256, @IsImage)";
                Add(insert, "@MessageId", submission.MessageId);
                Add(insert, "@FileName", a.FileName);
                Add(insert, "@ContentType", a.ContentType);
                Add(insert, "@Bytes", a.Bytes);
                Add(insert, "@StoredPath", a.StoredPath);
                Add(insert, "@Sha256", a.Sha256);
                Add(insert, "@IsImage", a.IsImage ? 1 : 0);
                insert.ExecuteNonQuery();
            }

            tx.Commit();
            return true;
        }
    });

    public Task UpdateEmailSubmissionAsync(EmailSubmissionRecord submission) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = @"UPDATE EmailSubmissions SET Status=@Status, ReviewNote=@ReviewNote,
                ReviewedAtUtc=@ReviewedAtUtc, TicketId=@TicketId, ParseWarning=@ParseWarning,
                MerchantName=@MerchantName, DerivedJson=@DerivedJson, ReplySentUtc=@ReplySentUtc,
                ReplyTemplate=@ReplyTemplate, ReplyMessageId=@ReplyMessageId, ReplyTo=@ReplyTo,
                UpdatedUtc=@UpdatedUtc WHERE MessageId=@MessageId";
            Add(cmd, "@MessageId", submission.MessageId);
            Add(cmd, "@Status", submission.Status);
            Add(cmd, "@ReviewNote", submission.ReviewNote);
            Add(cmd, "@ReviewedAtUtc", submission.ReviewedAtUtc?.ToString("O"));
            Add(cmd, "@TicketId", submission.TicketId);
            Add(cmd, "@ParseWarning", submission.ParseWarning);
            Add(cmd, "@MerchantName", submission.MerchantName);
            Add(cmd, "@DerivedJson", submission.DerivedJson);
            Add(cmd, "@ReplySentUtc", submission.ReplySentUtc?.ToString("O"));
            Add(cmd, "@ReplyTemplate", submission.ReplyTemplate);
            Add(cmd, "@ReplyMessageId", submission.ReplyMessageId);
            Add(cmd, "@ReplyTo", submission.ReplyTo);
            Add(cmd, "@UpdatedUtc", submission.UpdatedUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    });

    public Task<EmailSubmissionRecord?> GetEmailSubmissionByTicketIdAsync(long ticketId) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM EmailSubmissions WHERE TicketId=@TicketId LIMIT 1";
            Add(cmd, "@TicketId", ticketId);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadEmailSubmission(r) : null;
        }
    });

    public Task<List<EmailSubmissionRecord>> ListEmailSubmissionsAsync(string? status = null) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = string.IsNullOrWhiteSpace(status)
                ? "SELECT * FROM EmailSubmissions ORDER BY ReceivedUtc DESC, CreatedUtc DESC LIMIT 1000"
                : "SELECT * FROM EmailSubmissions WHERE Status=@Status ORDER BY ReceivedUtc DESC, CreatedUtc DESC LIMIT 1000";
            if (!string.IsNullOrWhiteSpace(status)) Add(cmd, "@Status", status);
            using var r = cmd.ExecuteReader();
            var list = new List<EmailSubmissionRecord>();
            while (r.Read()) list.Add(ReadEmailSubmission(r));
            return list;
        }
    });

    public Task<Dictionary<string, int>> EmailStatusCountsAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT Status, COUNT(1) FROM EmailSubmissions GROUP BY Status";
            using var r = cmd.ExecuteReader();
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            while (r.Read()) result[r.GetString(0)] = r.GetInt32(1);
            return result;
        }
    });

    public Task RecordEmailPollRunAsync(EmailPollRunRecord run) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = @"INSERT INTO EmailPollRuns
                (StartedUtc, FinishedUtc, Polled, New, Duplicate, Failed, ErrorMessage)
                VALUES (@StartedUtc, @FinishedUtc, @Polled, @New, @Duplicate, @Failed, @ErrorMessage)";
            Add(cmd, "@StartedUtc", run.StartedUtc.ToString("O"));
            Add(cmd, "@FinishedUtc", run.FinishedUtc?.ToString("O"));
            Add(cmd, "@Polled", run.Polled);
            Add(cmd, "@New", run.New);
            Add(cmd, "@Duplicate", run.Duplicate);
            Add(cmd, "@Failed", run.Failed);
            Add(cmd, "@ErrorMessage", run.ErrorMessage);
            cmd.ExecuteNonQuery();
        }
    });

    public Task<EmailPollRunRecord?> GetLastEmailPollRunAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM EmailPollRuns ORDER BY rowid DESC LIMIT 1";
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new EmailPollRunRecord
            {
                StartedUtc = ReadDate(r, "StartedUtc"),
                FinishedUtc = DateTime.TryParse(Str(r, "FinishedUtc"), out var f) ? f : null,
                Polled = r.GetInt32(r.GetOrdinal("Polled")),
                New = r.GetInt32(r.GetOrdinal("New")),
                Duplicate = r.GetInt32(r.GetOrdinal("Duplicate")),
                Failed = r.GetInt32(r.GetOrdinal("Failed")),
                ErrorMessage = NullableStr(r, "ErrorMessage")
            };
        }
    });

    public Task RecordEmailDeadLetterAsync(EmailDeadLetterRecord deadLetter) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = @"INSERT INTO EmailInboxDeadLetters
                (MessageId, Reason, CapturedUtc, Replayable) VALUES (@MessageId, @Reason, @CapturedUtc, @Replayable)";
            Add(cmd, "@MessageId", deadLetter.MessageId);
            Add(cmd, "@Reason", deadLetter.Reason);
            Add(cmd, "@CapturedUtc", deadLetter.CapturedUtc.ToString("O"));
            Add(cmd, "@Replayable", deadLetter.Replayable ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    });

    public Task<List<EmailDeadLetterRecord>> ListEmailDeadLettersAsync(int limit = 50) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM EmailInboxDeadLetters ORDER BY Id DESC LIMIT @Limit";
            Add(cmd, "@Limit", limit);
            using var r = cmd.ExecuteReader();
            var list = new List<EmailDeadLetterRecord>();
            while (r.Read())
            {
                list.Add(new EmailDeadLetterRecord
                {
                    Id = r.GetInt64(r.GetOrdinal("Id")),
                    MessageId = NullableStr(r, "MessageId"),
                    Reason = Str(r, "Reason"),
                    CapturedUtc = ReadDate(r, "CapturedUtc"),
                    Replayable = r.GetInt32(r.GetOrdinal("Replayable")) == 1
                });
            }
            return list;
        }
    });

    public Task<bool> TryAcquireInboxLeaseAsync(string owner, TimeSpan duration) => Task.Run(() =>
    {
        lock (_sync)
        {
            var now = DateTime.UtcNow;
            using (var clear = _connection.CreateCommand())
            {
                clear.CommandText = "DELETE FROM InboxLease WHERE ExpiresUtc < @Now";
                Add(clear, "@Now", now.ToString("O"));
                clear.ExecuteNonQuery();
            }
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = @"INSERT OR IGNORE INTO InboxLease (Id, OwnerInstance, ExpiresUtc)
                VALUES (1, @Owner, @Expires)";
            Add(cmd, "@Owner", owner);
            Add(cmd, "@Expires", now.Add(duration).ToString("O"));
            return cmd.ExecuteNonQuery() > 0;
        }
    });

    public Task ReleaseInboxLeaseAsync(string owner) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "DELETE FROM InboxLease WHERE Id=1 AND OwnerInstance=@Owner";
            Add(cmd, "@Owner", owner);
            cmd.ExecuteNonQuery();
        }
    });

    private static EmailSubmissionRecord ReadEmailSubmission(SqliteDataReader r) => new()
    {
        MessageId = Str(r, "MessageId"),
        Sender = Str(r, "Sender"),
        Subject = NullableStr(r, "Subject"),
        ReceivedUtc = DateTime.TryParse(Str(r, "ReceivedUtc"), out var received) ? received : null,
        BodyText = NullableStr(r, "BodyText"),
        BodyHash = NullableStr(r, "BodyHash"),
        Status = Str(r, "Status"),
        MerchantName = NullableStr(r, "MerchantName"),
        DerivedJson = NullableStr(r, "DerivedJson"),
        ParseWarning = NullableStr(r, "ParseWarning"),
        ReviewNote = NullableStr(r, "ReviewNote"),
        ReviewedAtUtc = DateTime.TryParse(Str(r, "ReviewedAtUtc"), out var reviewed) ? reviewed : null,
        TicketId = r.IsDBNull(r.GetOrdinal("TicketId")) ? null : r.GetInt64(r.GetOrdinal("TicketId")),
        ReplySentUtc = DateTime.TryParse(Str(r, "ReplySentUtc"), out var replied) ? replied : null,
        ReplyTemplate = NullableStr(r, "ReplyTemplate"),
        ReplyMessageId = NullableStr(r, "ReplyMessageId"),
        ReplyTo = NullableStr(r, "ReplyTo"),
        CreatedUtc = ReadDate(r, "CreatedUtc"),
        UpdatedUtc = ReadDate(r, "UpdatedUtc")
    };

    public Task AddTicketEventAsync(long ticketId, string message) => Task.Run(() =>
    {
        lock (_sync) AddEvent(ticketId, message);
    });

    public Task<List<string>> GetTicketEventsAsync(long ticketId) => Task.Run(() =>
    {
        lock (_sync)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT Message FROM TicketEvents WHERE TicketId=@Id ORDER BY Id";
            Add(cmd, "@Id", ticketId);
            using var r = cmd.ExecuteReader();
            var list = new List<string>();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    });

    private void AddEvent(long ticketId, string message)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "INSERT INTO TicketEvents (TicketId, AtUtc, Message) VALUES (@Id, @At, @Message)";
        Add(cmd, "@Id", ticketId);
        Add(cmd, "@At", DateTime.UtcNow.ToString("O"));
        Add(cmd, "@Message", message);
        cmd.ExecuteNonQuery();
    }
}
