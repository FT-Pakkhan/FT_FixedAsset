Fast Track Fixed Asset - Version Patch V6 (22/11/2026)
=====================================================
For: clients on the standard Fast Track program (GitHub master branch), currently on V5.
Not for Kossan (Kossan has its own program).
Older databases (before V5, e.g. FA_NewIQ) are also covered: part 0 of the database script adds the
earlier-version tables / columns they miss. On a V5 database part 0 changes nothing.


WHAT'S NEW IN V6
----------------
1. Run Depreciation
   - Much faster (new database indexes; about 4x faster on 10,000 assets).
   - Runs in the background with a progress window: assets done / total, errors so far,
     time left, Stop button, "Run in Background". Summary at the end
     (Generated / Skipped / Errors / Time Taken) with an error list that can be
     searched, sorted and downloaded as CSV.
   - Run Depreciation filters now also work for Project, Cost Centre D1-D5 and Indicator 1-6.
   - While depreciation is running, posting / cancelling documents dated in that month,
     importing assets / transactions and a second depreciation run are blocked with a message.
   - "Missing depreciation" check: corrected, but turned OFF - Run Depreciation does not stop an asset
     because an earlier month has no depreciation (same as before V6).
   - "Last Run Result" button (Depreciation Widget): shows how the last run ended, also after the
     user closed the portal during "Run in Background" (Completed / Stopped / Interrupted, counts,
     error list). While a run is still going, opening the Depreciation Widget shows the progress.
   - Each asset is saved completely or not at all: if the SQL connection is lost or the SQL process
     is killed during a run, the asset being processed is rolled back (no half journal).
   - Connection lost: the run reconnects by itself (3 tries, 5 seconds apart). If the database stays
     unreachable, the run stops with "Database connection lost after X of Y assets".
   - Continue: a stopped / interrupted run shows "Continue (n)". It runs the same period again for
     the assets not processed yet and the ones with errors only. Assets already generated or skipped
     are not touched again. A run that finished with errors shows "Re-run Errors (n)" (fix the errors first).
   - Reset Database also clears the depreciation run log (run history, asset lists and error lists).
     Password Administration settings / history are kept, like the users and Company Setup.
2. Posting Widget
   - Preview / Post now filter by Project From/To and Cost Centre D1-D5 From/To.
3. Data Import (Excel templates for F/A Class, Group, Master, Indicator, Location and the transactions).
   - "Run Simulation" checks the file without saving anything.
   - After Import / Simulation a summary window shows (like Run Depreciation): Records Valid / Imported,
     Errors, Saved, Time Taken, and the details per row with search, sort, "Errors only" and CSV download.
   - New "Import Mode" for master data (Class, Group, Indicator, Location, Fixed Asset Master):
       Add New          - every row is a new record (as before).
       Update Existing  - each row finds the record by its code (F/A Code, Group Code, ...) and changes only
                          the columns that are filled in; empty cells keep the current value.
     Same rules as editing on the screen: fields locked there (e.g. cost / dates of an asset with posted
     transactions, fields taken from the F/A Group when "Sync with F/A Group" is ticked) cannot be changed,
     and the change history / "Updated By" are recorded. Codes not found, or listed twice, are errors.
     Run Simulation works the same way; any error = nothing is saved.
4. Password Administration (password rules, expiry, lock after failed logons).
   - A locked user unlocks by itself after "Users Account Lock Duration" minutes.
   - To unlock now: Profile > Staff > open the user > Edit > untick "Locked" > Save.
     (This also resets Failed Logon Attempts.)
   - If the only administrator is locked, wait for the lock duration, or run on the company FA DB:
       UPDATE SystemUsers SET IsLocked = 0, FailedLogonCount = 0, LockedDate = NULL
       WHERE Oid = (SELECT Oid FROM PermissionPolicyUser WHERE UserName = 'the user name');
5. Confirmation boxes (Run Depreciation, Post, Delete, ...) now use the same popup
   as the Cancel button instead of the browser's box.
6. Crystal report viewer no longer moves to the right on every Next Page
   (happened when Windows display scaling was not 100%).
7. General Settings: new "Project" caption (above Cost Centre D1). Like the Cost Centre and
   Indicator captions, it renames Project on the asset screen, lists, widgets and report filters
   (e.g. "Plant" gives "Plant", "Plant From", "Plant To"). Default: Project.
8. Transaction documents (Write Off ... Revalue Residual Value): Document No. is now always saved.
   Before, it could be stored as 0 (the screen still showed the number), and "Save and Close" could show
   "Cannot access a disposed object". Imported transactions also get their Document No. now.
   Documents already saved with 0: run "Optional - Repair Document No 0.sql" (lists first, then repairs),
   or open the document > Edit > Save and Close.
9. Location quantity (FTS11FAM1): cancelling a Write Off / Disposal / Correction Out / Transferred Out /
   Reclassed Out / Move with SEVERAL assets now puts the quantity back for every asset (before, only one).
   An asset missing its quantity got no journal line from later documents (e.g. Adjust Acc. Depr,
   Revalue), so they did not show in its Trans. Log. Repair existing cases with
   "Optional - Repair location quantity (FTS11FAM1).sql" (lists first), then cancel and re-enter those
   documents.
10. Quantities with decimals (e.g. 0.5): the asset's current quantity (SQuantity) was stored as a whole
   number, so an asset with 0.5 left showed 0 - Run Depreciation skipped it and it could not be picked on
   Write Off / Disposal / Correction Out / Transferred Out / Reclassed Out lines (1.5 showed 1). Part 6c of the
   database script stores it with decimals and recalculates it for every asset.
   To enter quantities with decimals, set General Settings > Quantity Decimals to 1 or more (default 0 =
   whole numbers only; Data Import then rejects 0.5).
11. Location codes longer than 8 characters (e.g. 4F-OF0001): saving or importing an asset at such a location
   failed with "String or binary data would be truncated ... table FTS11FAM1, column 'Location'", because
   the location quantity table only kept 8 characters. Depreciation and transaction journals also cut the
   code to 8 characters without an error. Part 6d of the database script allows 100 characters everywhere,
   and the Location screen now accepts codes up to 100 characters (was 8). The location code is not sent to SAP.
12. Data Import checks the length of every text value against the database column before saving: a value that is
   too long now shows e.g. "U_FAName: '...' is too long (150 characters) - maximum 100 characters" for that row,
   instead of SQL's "String or binary data would be truncated".


HOW TO INSTALL
--------------
Do it outside office hours. Nobody should be using the Fixed Asset system.

Step 1 - Backup
   a. Back up every company FA database (FA_xxx). FA_COMMON is not changed.
   b. Copy the whole IIS Fixed Asset folder (e.g. C:\inetpub\wwwroot\FixedAsset) to a backup folder.

Step 2 - Optional: check for missing depreciation (read-only, every company FA database)
   The check is OFF in Run Depreciation, so this step is only to find gaps if you want to fill them.
   a. Open "Optional - Check missing depreciation before patch (read-only).sql" in SSMS.
   b. Change @Before to the first day of the next month to be depreciated
      (e.g. '2026-12-01' before running December 2026).
   c. Execute on the company database. It changes nothing.
   d. If it lists assets: those assets have a month without depreciation. Discuss with the
      client whether to run depreciation for the missing month(s).

Step 3 - Database patch (every company FA database)
   a. Open "Run this Script at your FA DB to patch.sql" in SSMS.
   b. Select the company FA database (NOT FA_COMMON, NOT the SAP database).
   c. Execute (F5). It takes a few seconds to a few minutes (index build on big databases).
   d. The last result row must show OK in every column.
   e. Repeat for each company FA database.
   Notes:
   - Safe to run again.
   - If you see "This is not a Fixed Asset company database", you picked the wrong
     database. Nothing was changed. Ignore any other errors listed after it.
   - Database already patched with V6 before 08/12/2026: run the whole script again (adds parts 6b, 6c and 6d),
     then "Optional - Repair location quantity (FTS11FAM1).sql". Or, for the missing depreciation check only, run
     "Optional - Turn off missing depreciation check.sql" on it (or run the whole patch again).
   - Parts 5 and 6 replace sp_FTS11_PrepareJEPreview and sp_FTS11_GenerateDeprn with the
     standard Fast Track version. If this client has a customised version of either
     procedure, compare first (SSMS > right-click > Modify) and merge by hand.
   - Part 0 (older databases only) may also print:
       "SBO_SP_PostTransactionNotice replaced with the standard version" - its old
         FTS11FAM2 insert would fail after the new columns. If this client had other changes in
         that procedure, merge them back from the Step 1 backup.
       "sp_FTS11_RegenerateView updated" - the G/L account lists now show all postable accounts
         (not only Level 5). Open Company Setup and Save once to refresh the account lists.
     Part 0 does not touch client-specific objects (report functions, report grouping captions,
     extra tables).

Step 4 - Program files
   a. Stop the Fixed Asset site in IIS (or stop its Application Pool).
   b. Copy everything inside
      "Copy and Replace Files inside this folder to IIS Fixed Asset bin folder"
      into the site's bin folder and replace.
   c. Copy everything inside
      "Copy and Replace Files inside this folder to IIS Fixed Asset main folder"
      into the site's main folder (the folder with Default.aspx, Login.aspx, Web.config) and replace.
   d. Do NOT replace Web.config. V6 needs no Web.config change.
   e. Start the site / Application Pool again.
   f. Recommended: IIS Manager > Application Pools > the Fixed Asset pool > Advanced Settings >
      Process Model > Idle Time-out (minutes) = 0 (default 20).
      IIS stops an idle site after 20 minutes without users. A depreciation run in the background does
      not count as a user, so a long run could be cut off after everybody closed the portal.
      (If that happens anyway: Last Run Result > Continue.)

Step 5 - Test (log in to a company)
   [ ] Log in works.
   [ ] Fixed Asset Reports > Preview a report > click Next Page a few times: the report does not move.
   [ ] Posting Widget > set a Cost Centre D1 From/To > Preview: only that cost centre is shown.
       (Do not click Post unless the client wants to post.)
   [ ] Depreciation Widget > Run Depreciation on the next month (or a test company):
       the progress window shows, then the summary.
   [ ] Depreciation Widget > Last Run Result: the summary of that run shows again.
   [ ] Data Import screen opens and template download works.


KNOWN ISSUE (not caused by V6, same as before the patch)
-----------
These Fixed Asset Reports may show "The report you requested requires further information"
(a database log-on box) instead of the report:
   F/A Ledger, F/A Transaction - Acquisition, F/A Transaction - Disposal,
   F/A Transaction - Review Useful Life
These reports were saved in Crystal with the old "SQL Server Native Client 10" driver (SQLNCLI10), which is
not installed on newer servers.
Quick fix (tested, all 4 reports then open): install SQL Server 2008 R2 Native Client x64 on the IIS server.
   - Download from Microsoft: https://www.microsoft.com/en-us/download/details.aspx?id=57606
     pick "2008 R2 ENU-1033 / x64 / sqlncli.msi" (7.8 MB, version 10.50.6560, TLS 1.2 capable).
   - Run it as administrator, accept the licence, finish. No restart of Windows or IIS needed.
   - Check: Control Panel > Programs shows "Microsoft SQL Server 2008 R2 Native Client 10.53.6560.0".
Permanent fix: open each .rpt in Crystal Reports > Database > Set Datasource Location > point it to the FA
database with a current OLE DB driver (MSOLEDBSQL) > save.
Do not type the password into the log-on box for users.


IF SOMETHING GOES WRONG
-----------------------
- Program: stop the site, copy the backed-up IIS folder back, start the site.
- Database: restore the backup from Step 1. The new indexes and tables are harmless with
  the old program; the two procedures (parts 5 and 6) can be restored from the backup.


FILES IN THIS PATCH
-------------------
Run this Script at your FA DB to patch.sql                   - database patch (parts 0-8, 6b-6d in one file)
Optional - Check missing depreciation before patch (read-only).sql
Optional - Turn off missing depreciation check.sql            - for databases patched with V6 before 04/12/2026
Optional - Repair Document No 0.sql                          - sets Document No. = DocEntry where it is 0 (lists first)
Optional - Repair location quantity (FTS11FAM1).sql          - rebuilds wrong location quantities from the journal (lists first)
Copy and Replace Files ... bin folder\                       - program DLLs (FT_FixedAsset.*, FileSystemData,
                                                               DevExpress Spreadsheet / Docs for Data Import)
Copy and Replace Files ... main folder\                      - Reports.aspx, DeprnProgress.aspx, ImportDownload.ashx, ImportResult.aspx
