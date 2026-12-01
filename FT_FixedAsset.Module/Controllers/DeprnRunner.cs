using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Hosting;

namespace FT_FixedAsset.Module.Controllers
{
    /// <summary>
    /// Runs depreciation in the background so the screen is not blocked:
    /// the button returns at once and the progress window (DeprnProgress.aspx) shows
    /// done / total / errors while it runs and the summary when it ends.
    /// - Each asset goes through sp_FTS11_GenerateDeprn as before, now inside its own transaction:
    ///   a killed / lost connection rolls the whole asset back (no half journal).
    /// - The asset list of every run is kept in FTS11DRL2 with the result per asset
    ///   (G generated, S skipped, E error, blank = not processed), saved in the same transaction.
    /// - Connection lost: reconnects (3 tries); if the database stays away the run stops with a clear note.
    /// - Continue: a stopped / interrupted run (or one with errors) can be continued with only the
    ///   assets that are not done yet.
    /// Progress, result and error lines are kept in FTS11ODRL / FTS11DRL1 / FTS11DRL2.
    /// </summary>
    public static class DeprnRunner
    {
        /// <summary>Opens the progress window for a run (set by the web module).</summary>
        public static Action<int> ShowProgress;

        /// <summary>Session key holding the company connection for the progress window.</summary>
        public const string SessionConnKey = "FT_DeprnConn";

        /// <summary>Session key holding the user name (Continue starts a run as this user).</summary>
        public const string SessionUserKey = "FT_DeprnUser";

        private const int ReconnectTries = 3;
        private const int ReconnectWaitMs = 5000;

        public sealed class Asset
        {
            public int FAKey;
            public string FACode;
        }

        /// <summary>
        /// Registers the run (one at a time; blocks postings into the period) and starts it in the background.
        /// Returns the run id, or 0 with <paramref name="blockMessage"/>.
        /// </summary>
        public static int Start(string connectionString, DateTime dateFrm, DateTime dateTo, string userCode, List<Asset> assets, out string blockMessage)
        {
            return Start(connectionString, dateFrm, dateTo, userCode, assets, 0, out blockMessage);
        }

        private static int Start(string connectionString, DateTime dateFrm, DateTime dateTo, string userCode, List<Asset> assets, int continueOf, out string blockMessage)
        {
            DeprnRunLock.EnsureTables(connectionString);
            int runId = DeprnRunLock.Start(connectionString, dateFrm, dateTo, userCode, assets.Count, out blockMessage);
            if (runId == 0) return 0;

            try
            {
                SaveAssetList(connectionString, runId, assets, continueOf);
            }
            catch (Exception ex)
            {
                DeprnRunLock.Finish(connectionString, runId, false, 0, "Could not save the asset list: " + ex.Message);
                blockMessage = "Could not start the depreciation run: " + ex.Message;
                return 0;
            }

            if (HostingEnvironment.IsHosted)
                // ASP.NET knows about it: on an app restart the token is signalled and the run is closed properly
                HostingEnvironment.QueueBackgroundWorkItem(ct => Run(connectionString, runId, dateFrm, dateTo, userCode, assets, ct));
            else
                Task.Run(() => Run(connectionString, runId, dateFrm, dateTo, userCode, assets, CancellationToken.None));
            return runId;
        }

        // the run's asset list (FTS11DRL2, Result blank = not processed yet)
        private static void SaveAssetList(string cs, int runId, List<Asset> assets, int continueOf)
        {
            var dt = new DataTable();
            dt.Columns.Add("RunEntry", typeof(int));
            dt.Columns.Add("Seq", typeof(int));
            dt.Columns.Add("FAKey", typeof(int));
            dt.Columns.Add("FACode", typeof(string));
            for (int i = 0; i < assets.Count; i++)
                dt.Rows.Add(runId, i + 1, assets[i].FAKey, assets[i].FACode);

            using (var conn = new SqlConnection(cs))
            {
                conn.Open();
                using (var bulk = new SqlBulkCopy(conn) { DestinationTableName = "dbo.FTS11DRL2", BulkCopyTimeout = 300 })
                {
                    foreach (DataColumn c in dt.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
                    bulk.WriteToServer(dt);
                }
                if (continueOf > 0)
                    using (var cmd = new SqlCommand("UPDATE dbo.FTS11ODRL SET ContOf = @p WHERE DocEntry = @id", conn))
                    {
                        cmd.Parameters.Add("@p", SqlDbType.Int).Value = continueOf;
                        cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                        cmd.ExecuteNonQuery();
                    }
            }
        }

        private sealed class AssetResult
        {
            public string Error;          // null = OK (generated or skipped)
            public bool ConnectionLost;   // nothing saved for this asset, the database could not be reached
        }

        private static void Run(string cs, int runId, DateTime dateFrm, DateTime dateTo, string userCode, List<Asset> assets, CancellationToken ct)
        {
            int done = 0, errors = 0;
            bool ok = false;
            string note = null;
            SqlConnection conn = null;
            try
            {
                conn = new SqlConnection(cs);
                conn.Open();

                var beat = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < assets.Count; i++)
                {
                    Asset a = assets[i];
                    if (ct.IsCancellationRequested) { note = "Stopped after " + done.ToString("N0") + " of " + assets.Count.ToString("N0") + " assets (web server restarting). Click Continue to finish the rest."; break; }

                    AssetResult res = ProcessAsset(conn, runId, i + 1, dateFrm, dateTo, a, userCode);
                    if (res.ConnectionLost)
                    {
                        conn = Reconnect(cs, conn, ct);
                        if (conn != null) res = ProcessAsset(conn, runId, i + 1, dateFrm, dateTo, a, userCode);   // same asset once more
                        if (conn == null || res.ConnectionLost)
                        {
                            note = "Database connection lost after " + done.ToString("N0") + " of " + assets.Count.ToString("N0") + " assets (" + a.FACode +
                                   " was not saved). Click Continue to finish the remaining assets.";
                            break;
                        }
                    }

                    if (res.Error != null)
                    {
                        errors++;
                        AddError(conn, runId, errors, a, res.Error);
                    }
                    done++;

                    if (beat.ElapsedMilliseconds >= 1000)   // progress for the window + keeps the lock alive
                    {
                        beat.Restart();
                        if (Beat(conn, runId, done, errors)) { note = "Stopped by user after " + done.ToString("N0") + " of " + assets.Count.ToString("N0") + " assets. Click Continue to finish the rest."; break; }
                    }
                }
                ok = note == null;
            }
            catch (Exception ex)
            {
                note = "Stopped after " + done.ToString("N0") + " of " + assets.Count.ToString("N0") + " assets: " + ex.Message + ". Click Continue to finish the rest.";
            }
            finally
            {
                if (conn != null) conn.Dispose();
                int generated = -1, skipped = -1, errCnt = errors;
                try
                {
                    int[] c = ResultCounts(cs, runId);
                    generated = c[0]; skipped = c[1]; errCnt = c[2];
                }
                catch { /* counts are informative only */ }
                DeprnRunLock.Finish(cs, runId, ok, done, generated, skipped, errCnt, note);
            }
        }

        /// <summary>
        /// sp_FTS11_GenerateDeprn for one asset (same call as GenController.GenerateDeprn) in its own transaction,
        /// together with the asset's result in FTS11DRL2: both are saved, or neither.
        /// </summary>
        private static AssetResult ProcessAsset(SqlConnection conn, int runId, int seq, DateTime dateFrm, DateTime dateTo, Asset a, string userCode)
        {
            for (int attempt = 1; ; attempt++)
            {
                SqlTransaction tr = null;
                try
                {
                    tr = conn.BeginTransaction();
                    string spCode = null, spMsg = null, result = null, outMsg = null;
                    using (var cmd = new SqlCommand(
                        "DECLARE @t0 DATETIME = GETDATE(), @msg NVARCHAR(255) = ''; " +
                        "EXEC sp_FTS11_GenerateDeprn '" + dateFrm.ToString("yyyyMMdd") + "', '" + dateTo.ToString("yyyyMMdd") + "', " +
                        a.FAKey + ", '" + userCode.Replace("'", "''") + "', @ErrorMsg = @msg OUTPUT; " +
                        "DECLARE @res NCHAR(1) = CASE WHEN ISNULL(@msg, '') <> '' THEN 'E' " +
                        "  WHEN EXISTS (SELECT 1 FROM FTS11JDT1 T0 INNER JOIN FTS11STRN T1 ON T0.TransType = T1.Code " +
                        "               WHERE T0.FAKey = @k AND T0.AcctCat = 'ACCU' AND T1.U_TrnsGrp = 'DEP' AND T0.TransStatus <> 'C' AND T0.CreateDate >= @t0) THEN 'G' ELSE 'S' END; " +
                        "UPDATE dbo.FTS11DRL2 SET Result = @res WHERE RunEntry = @run AND Seq = @seq; " +
                        "SELECT 'FT_RESULT' AS FT_Tag, @res AS Result, @msg AS Msg;", conn, tr))
                    {
                        cmd.CommandTimeout = 0;
                        cmd.Parameters.Add("@k", SqlDbType.Int).Value = a.FAKey;
                        cmd.Parameters.Add("@run", SqlDbType.Int).Value = runId;
                        cmd.Parameters.Add("@seq", SqlDbType.Int).Value = seq;
                        using (SqlDataReader r = cmd.ExecuteReader())
                        {
                            do
                            {
                                while (r.Read())
                                {
                                    if (r.FieldCount == 3 && r.GetName(0) == "FT_Tag")
                                    {
                                        result = Convert.ToString(r[1]);
                                        outMsg = Convert.ToString(r[2]);
                                    }
                                    else if (r.FieldCount >= 2) { spCode = Convert.ToString(r[0]); spMsg = Convert.ToString(r[1]); }
                                }
                            } while (r.NextResult());
                        }
                    }
                    tr.Commit();

                    if (result == "E") return new AssetResult { Error = !string.IsNullOrWhiteSpace(outMsg) ? outMsg : !string.IsNullOrWhiteSpace(spMsg) ? spMsg : "Error " + spCode };
                    if (spCode != null && spCode != "0") return new AssetResult { Error = string.IsNullOrWhiteSpace(spMsg) ? "Error " + spCode : spMsg };
                    return new AssetResult();
                }
                catch (Exception ex)
                {
                    try { if (tr != null && tr.Connection != null) tr.Rollback(); } catch { /* the server rolls back a broken connection itself */ }
                    if (!IsAlive(conn)) return new AssetResult { ConnectionLost = true };

                    // deadlock victim: the asset was rolled back, try it once more
                    var sqlEx = ex as SqlException;
                    if (sqlEx != null && sqlEx.Number == 1205 && attempt < 2) continue;

                    // the asset was rolled back: record it as an error (in its own statement, outside the rolled back transaction)
                    MarkResult(conn, runId, seq, "E");
                    return new AssetResult { Error = ex.Message };
                }
            }
        }

        private static bool IsAlive(SqlConnection conn)
        {
            if (conn == null || conn.State != ConnectionState.Open) return false;
            try
            {
                using (var cmd = new SqlCommand("SELECT 1", conn) { CommandTimeout = 15 })
                    cmd.ExecuteScalar();
                return true;
            }
            catch { return false; }
        }

        // new connection after a lost one; null when the database cannot be reached
        private static SqlConnection Reconnect(string cs, SqlConnection old, CancellationToken ct)
        {
            try { old.Dispose(); } catch { }
            try { SqlConnection.ClearPool(old); } catch { }
            for (int i = 0; i < ReconnectTries && !ct.IsCancellationRequested; i++)
            {
                if (ct.WaitHandle.WaitOne(ReconnectWaitMs)) break;
                var conn = new SqlConnection(cs);
                try { conn.Open(); return conn; }
                catch { conn.Dispose(); }
            }
            return null;
        }

        private static void MarkResult(SqlConnection conn, int runId, int seq, string result)
        {
            try
            {
                using (var cmd = new SqlCommand("UPDATE dbo.FTS11DRL2 SET Result = @res WHERE RunEntry = @run AND Seq = @seq", conn))
                {
                    cmd.Parameters.Add("@res", SqlDbType.NChar, 1).Value = result;
                    cmd.Parameters.Add("@run", SqlDbType.Int).Value = runId;
                    cmd.Parameters.Add("@seq", SqlDbType.Int).Value = seq;
                    cmd.ExecuteNonQuery();
                }
            }
            catch { /* blank = picked up again by Continue */ }
        }

        // generated / skipped / error assets of a run (FTS11DRL2)
        private static int[] ResultCounts(string cs, int runId)
        {
            using (var conn = new SqlConnection(cs))
            using (var cmd = new SqlCommand(
                "SELECT SUM(CASE WHEN Result = 'G' THEN 1 ELSE 0 END), SUM(CASE WHEN Result = 'S' THEN 1 ELSE 0 END), " +
                "       SUM(CASE WHEN Result = 'E' THEN 1 ELSE 0 END), SUM(CASE WHEN ISNULL(Result, '') = '' THEN 1 ELSE 0 END) " +
                "FROM dbo.FTS11DRL2 WHERE RunEntry = @id", conn))
            {
                cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                conn.Open();
                using (SqlDataReader r = cmd.ExecuteReader())
                {
                    r.Read();
                    return new[] { r.IsDBNull(0) ? 0 : r.GetInt32(0), r.IsDBNull(1) ? 0 : r.GetInt32(1),
                                   r.IsDBNull(2) ? 0 : r.GetInt32(2), r.IsDBNull(3) ? 0 : r.GetInt32(3) };
                }
            }
        }

        private static void AddError(SqlConnection conn, int runId, int lineNum, Asset a, string message)
        {
            try
            {
                using (var cmd = new SqlCommand("INSERT INTO dbo.FTS11DRL1 (RunEntry, LineNum, FAKey, FACode, Message) VALUES (@r, @l, @k, @c, @m)", conn))
                {
                    cmd.Parameters.Add("@r", SqlDbType.Int).Value = runId;
                    cmd.Parameters.Add("@l", SqlDbType.Int).Value = lineNum;
                    cmd.Parameters.Add("@k", SqlDbType.Int).Value = a.FAKey;
                    cmd.Parameters.Add("@c", SqlDbType.NVarChar, 200).Value = (object)a.FACode ?? DBNull.Value;
                    cmd.Parameters.Add("@m", SqlDbType.NVarChar, 1000).Value = message.Length > 1000 ? message.Substring(0, 1000) : message;
                    cmd.ExecuteNonQuery();
                }
            }
            catch { /* the count is still kept in FTS11ODRL */ }
        }

        // progress heartbeat; returns true when the user pressed Stop
        private static bool Beat(SqlConnection conn, int runId, int done, int errors)
        {
            try
            {
                using (var cmd = new SqlCommand(
                    "UPDATE dbo.FTS11ODRL SET Done = @d, ErrCnt = @e, LastBeat = GETDATE() WHERE DocEntry = @id AND Status = 'R'; " +
                    "SELECT StopReq FROM dbo.FTS11ODRL WHERE DocEntry = @id", conn))
                {
                    cmd.Parameters.Add("@d", SqlDbType.Int).Value = done;
                    cmd.Parameters.Add("@e", SqlDbType.Int).Value = errors;
                    cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                    object stop = cmd.ExecuteScalar();
                    return stop is bool b && b;
                }
            }
            catch { return false; }
        }

        #region Continue
        // assets of a run still to do: not processed (blank) or error (E).
        // Safety net: a blank asset that already got its depreciation in this run (journal created since the run started) is left out.
        private const string RemainingSql =
            "SELECT L.FAKey, L.FACode, L.Result FROM dbo.FTS11DRL2 L " +
            "WHERE L.RunEntry = @id AND (L.Result = 'E' OR (ISNULL(L.Result, '') = '' AND NOT EXISTS (" +
            "   SELECT 1 FROM FTS11JDT1 J INNER JOIN FTS11STRN S ON J.TransType = S.Code " +
            "   WHERE J.FAKey = L.FAKey AND J.AcctCat = 'ACCU' AND S.U_TrnsGrp = 'DEP' AND J.TransStatus <> 'C' " +
            "     AND J.CreateDate >= @start AND J.DocDate BETWEEN @pf AND @pt))) " +
            "ORDER BY L.Seq";

        /// <summary>What Continue would do for a run.</summary>
        public sealed class ContinueInfo
        {
            public int NotProcessed, Errors, ContinuedBy;
            public bool HasList;
        }

        public static ContinueInfo GetContinueInfo(string cs, int runId)
        {
            var info = new ContinueInfo();
            using (var conn = new SqlConnection(cs))
            {
                conn.Open();
                using (var cmd = new SqlCommand(
                    "IF OBJECT_ID('dbo.FTS11DRL2') IS NULL OR COL_LENGTH('dbo.FTS11ODRL','ContOf') IS NULL SELECT 0, 0 ELSE " +
                    "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.FTS11DRL2 WHERE RunEntry = @id) THEN 1 ELSE 0 END, " +
                    "       ISNULL((SELECT TOP 1 DocEntry FROM dbo.FTS11ODRL WHERE ContOf = @id ORDER BY DocEntry DESC), 0)", conn))
                {
                    cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        r.Read();
                        info.HasList = Convert.ToInt32(r[0]) == 1;
                        info.ContinuedBy = Convert.ToInt32(r[1]);
                    }
                }
                if (!info.HasList) return info;
                RunInfoEx run = ReadRun(conn, runId);
                if (run == null) return info;
                foreach (var row in Remaining(conn, run))
                    if (row[2] == "E") info.Errors++; else info.NotProcessed++;
            }
            return info;
        }

        /// <summary>
        /// Starts a new run with the assets of <paramref name="runId"/> that are not done yet (same dates).
        /// Returns the new run id, or 0 with <paramref name="message"/>.
        /// </summary>
        public static int Continue(string cs, int runId, string userCode, out string message)
        {
            message = null;
            RunInfoEx run;
            var assets = new List<Asset>();
            using (var conn = new SqlConnection(cs))
            {
                conn.Open();
                run = ReadRun(conn, runId);
                if (run == null) { message = "Run not found."; return 0; }
                if (run.Status == "R" && !run.Stale) { message = "This run is still running."; return 0; }
                if (run.ContinuedBy > 0) { message = "This run was already continued in run " + run.ContinuedBy + "."; return 0; }
                foreach (var row in Remaining(conn, run))
                    assets.Add(new Asset { FAKey = int.Parse(row[0]), FACode = row[1] });
            }
            if (assets.Count == 0) { message = "Nothing left to do in this run."; return 0; }
            return Start(cs, run.DateFrm, run.DateTo, userCode, assets, runId, out message);
        }

        private sealed class RunInfoEx
        {
            public int Id;
            public DateTime DateFrm, DateTo, PrdFrom, PrdTo, StartDate;
            public string Status;
            public bool Stale;
            public int ContinuedBy;
        }

        private static RunInfoEx ReadRun(SqlConnection conn, int runId)
        {
            using (var cmd = new SqlCommand(
                "SELECT DateFrm, DateTo, PrdFrom, PrdTo, StartDate, Status, " +
                "CASE WHEN LastBeat < DATEADD(MINUTE, -" + DeprnRunLock.StaleMinutes + ", GETDATE()) THEN 1 ELSE 0 END, " +
                "ISNULL((SELECT TOP 1 C.DocEntry FROM dbo.FTS11ODRL C WHERE C.ContOf = R.DocEntry ORDER BY C.DocEntry DESC), 0) " +
                "FROM dbo.FTS11ODRL R WHERE DocEntry = @id", conn))
            {
                cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                using (SqlDataReader r = cmd.ExecuteReader())
                {
                    if (!r.Read()) return null;
                    return new RunInfoEx
                    {
                        Id = runId,
                        DateFrm = r.GetDateTime(0), DateTo = r.GetDateTime(1), PrdFrom = r.GetDateTime(2), PrdTo = r.GetDateTime(3),
                        StartDate = r.GetDateTime(4), Status = r.GetString(5), Stale = r.GetInt32(6) == 1, ContinuedBy = r.GetInt32(7)
                    };
                }
            }
        }

        private static List<string[]> Remaining(SqlConnection conn, RunInfoEx run)
        {
            var list = new List<string[]>();
            using (var cmd = new SqlCommand(RemainingSql, conn))
            {
                cmd.CommandTimeout = 300;
                cmd.Parameters.Add("@id", SqlDbType.Int).Value = run.Id;
                cmd.Parameters.Add("@start", SqlDbType.DateTime).Value = run.StartDate;
                cmd.Parameters.Add("@pf", SqlDbType.DateTime).Value = run.PrdFrom;
                cmd.Parameters.Add("@pt", SqlDbType.DateTime).Value = run.PrdTo;
                using (SqlDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(new[] { r.GetInt32(0).ToString(), r.IsDBNull(1) ? "" : r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2).Trim() });
            }
            return list;
        }
        #endregion

        #region progress window data
        public sealed class Status
        {
            public int Run, Total, Done, Generated, Skipped, Errors, ElapsedSec;
            public string State, Period, StartBy, Started, Note;
            public bool StopRequested;
            public int ContinueOf, ContinuedBy, NotProcessed, ErrorAssets;
            public bool CanContinue;
            public List<string[]> ErrorLines = new List<string[]>();
        }

        /// <summary>The run in progress, or 0.</summary>
        public static int ActiveRunId(string cs)
        {
            using (var conn = new SqlConnection(cs))
            {
                conn.Open();
                using (var cmd = new SqlCommand(
                    "IF OBJECT_ID('dbo.FTS11ODRL') IS NULL SELECT 0 ELSE " +
                    "SELECT ISNULL((SELECT TOP 1 DocEntry FROM dbo.FTS11ODRL WHERE Status = 'R' AND LastBeat >= DATEADD(MINUTE, -" + DeprnRunLock.StaleMinutes + ", GETDATE()) ORDER BY DocEntry DESC), 0)", conn))
                    return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        /// <summary>The latest run (any status), or 0 when depreciation was never run with the progress window.</summary>
        public static int LastRunId(string cs)
        {
            using (var conn = new SqlConnection(cs))
            {
                conn.Open();
                using (var cmd = new SqlCommand(
                    "IF OBJECT_ID('dbo.FTS11ODRL') IS NULL SELECT 0 ELSE SELECT ISNULL((SELECT MAX(DocEntry) FROM dbo.FTS11ODRL), 0)", conn))
                    return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        public static Status GetStatus(string cs, int runId, int maxErrorLines)
        {
            using (var conn = new SqlConnection(cs))
            {
                conn.Open();
                var s = new Status { Run = runId };
                using (var cmd = new SqlCommand(
                    "SELECT Status, Total, Done, Generated, Skipped, ErrCnt, PrdFrom, PrdTo, StartBy, StartDate, " +
                    "DATEDIFF(SECOND, StartDate, CASE WHEN Status = 'R' THEN GETDATE() ELSE ISNULL(EndDate, LastBeat) END), Note, " +
                    "CASE WHEN Status = 'R' AND LastBeat < DATEADD(MINUTE, -" + DeprnRunLock.StaleMinutes + ", GETDATE()) THEN 1 ELSE 0 END, " +
                    "DATEDIFF(SECOND, StartDate, LastBeat) " +
                    "FROM dbo.FTS11ODRL WHERE DocEntry = @id", conn))
                {
                    cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        if (!r.Read()) return null;
                        string st = r.GetString(0);
                        bool stale = r.GetInt32(12) == 1;
                        // a run without progress for StaleMinutes is shown as interrupted
                        s.State = st == "R" ? (stale ? "interrupted" : "running") : st == "F" ? "finished" : st == "X" ? "interrupted" : "stopped";
                        s.Total = r.GetInt32(1); s.Done = r.GetInt32(2); s.Generated = r.GetInt32(3); s.Skipped = r.GetInt32(4); s.Errors = r.GetInt32(5);
                        s.Period = r.GetDateTime(6).ToString("dd/MM/yyyy") + " - " + r.GetDateTime(7).ToString("dd/MM/yyyy");
                        s.StartBy = r.IsDBNull(8) ? "" : r.GetString(8);
                        s.Started = r.GetDateTime(9).ToString("dd/MM/yyyy HH:mm");
                        s.ElapsedSec = stale ? (r.IsDBNull(13) ? 0 : r.GetInt32(13)) : (r.IsDBNull(10) ? 0 : r.GetInt32(10));
                        s.Note = r.IsDBNull(11) ? "" : r.GetString(11);
                        if (stale && s.Note == "") s.Note = "Interrupted (no progress for " + DeprnRunLock.StaleMinutes + " minutes). Click Continue to finish the rest.";
                    }
                }
                try
                {
                    using (var cmd = new SqlCommand("IF COL_LENGTH('dbo.FTS11ODRL','ContOf') IS NULL SELECT 0 ELSE SELECT ISNULL((SELECT ContOf FROM dbo.FTS11ODRL WHERE DocEntry = @id), 0)", conn))
                    {
                        cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                        s.ContinueOf = Convert.ToInt32(cmd.ExecuteScalar());
                    }
                }
                catch { }
                if (s.State == "running")
                {
                    using (var cmd = new SqlCommand("SELECT CASE WHEN COL_LENGTH('dbo.FTS11ODRL','StopReq') IS NULL THEN 0 ELSE (SELECT CAST(StopReq AS INT) FROM dbo.FTS11ODRL WHERE DocEntry = @id) END", conn))
                    {
                        cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                        s.StopRequested = Convert.ToInt32(cmd.ExecuteScalar()) == 1;
                    }
                }
                if (s.State != "running")
                {
                    // the per-asset results are exact, also for a run that was cut off
                    try
                    {
                        using (var cmd = new SqlCommand(
                            "IF OBJECT_ID('dbo.FTS11DRL2') IS NOT NULL AND COL_LENGTH('dbo.FTS11ODRL','ContOf') IS NOT NULL " +
                            "SELECT COUNT(*), SUM(CASE WHEN Result = 'G' THEN 1 ELSE 0 END), SUM(CASE WHEN Result = 'S' THEN 1 ELSE 0 END), " +
                            "       SUM(CASE WHEN Result = 'E' THEN 1 ELSE 0 END), (SELECT ContOf FROM dbo.FTS11ODRL WHERE DocEntry = @id) " +
                            "FROM dbo.FTS11DRL2 WHERE RunEntry = @id", conn))
                        {
                            cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                            using (SqlDataReader r = cmd.ExecuteReader())
                            {
                                if (r.Read() && r.GetInt32(0) > 0)
                                {
                                    s.Generated = r.GetInt32(1); s.Skipped = r.GetInt32(2); s.Errors = r.GetInt32(3);
                                    s.Done = s.Generated + s.Skipped + s.Errors;
                                    s.ContinueOf = r.IsDBNull(4) ? 0 : r.GetInt32(4);
                                }
                            }
                        }
                        ContinueInfo ci = GetContinueInfo(cs, runId);
                        s.ContinuedBy = ci.ContinuedBy;
                        s.NotProcessed = ci.NotProcessed;
                        s.ErrorAssets = ci.Errors;
                        s.CanContinue = ci.HasList && ci.ContinuedBy == 0 && (ci.NotProcessed + ci.Errors) > 0;
                    }
                    catch { /* older database without FTS11DRL2: summary only */ }
                }
                if (s.State != "running" && maxErrorLines > 0)
                {
                    using (var cmd = new SqlCommand("IF OBJECT_ID('dbo.FTS11DRL1') IS NOT NULL SELECT TOP (@n) FACode, Message FROM dbo.FTS11DRL1 WHERE RunEntry = @id ORDER BY LineNum", conn))
                    {
                        cmd.Parameters.Add("@n", SqlDbType.Int).Value = maxErrorLines;
                        cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                        using (SqlDataReader r = cmd.ExecuteReader())
                            while (r.Read()) s.ErrorLines.Add(new[] { r.IsDBNull(0) ? "" : r.GetString(0), r.IsDBNull(1) ? "" : r.GetString(1) });
                    }
                }
                return s;
            }
        }

        /// <summary>All error lines of a run (CSV download).</summary>
        public static List<string[]> AllErrors(string cs, int runId)
        {
            var list = new List<string[]>();
            using (var conn = new SqlConnection(cs))
            using (var cmd = new SqlCommand("IF OBJECT_ID('dbo.FTS11DRL1') IS NOT NULL SELECT FACode, Message FROM dbo.FTS11DRL1 WHERE RunEntry = @id ORDER BY LineNum", conn))
            {
                cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                conn.Open();
                using (SqlDataReader r = cmd.ExecuteReader())
                    while (r.Read()) list.Add(new[] { r.IsDBNull(0) ? "" : r.GetString(0), r.IsDBNull(1) ? "" : r.GetString(1) });
            }
            return list;
        }

        /// <summary>Stop button: the run stops after the current asset (assets already done stay done).</summary>
        public static void RequestStop(string cs, int runId)
        {
            using (var conn = new SqlConnection(cs))
            using (var cmd = new SqlCommand("UPDATE dbo.FTS11ODRL SET StopReq = 1 WHERE DocEntry = @id AND Status = 'R'", conn))
            {
                cmd.Parameters.Add("@id", SqlDbType.Int).Value = runId;
                conn.Open();
                cmd.ExecuteNonQuery();
            }
        }
        #endregion
    }
}
