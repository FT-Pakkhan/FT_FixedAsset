Fast Track Fixed Asset - KOSSAN Version Patch V6 (23/11/2026)
==============================================================
For: KOSSAN ONLY (Kossan program, GitHub branch Kossan-V6).
Standard clients use "Version Patch\Fast Track" instead.

This patch brings all standard enhancements up to V6 into the Kossan program, while keeping
Kossan's own changes:
   - Captions Plant, Project Code, Department, Area Code, Ref. Date 1, PO No., VR No.
   - Referenced Document and Component tabs on the asset, Kossan reports and numbering fixes.
It is a big step (Kossan had none of the standard enhancements before), so test on a COPY of
the Kossan database first.


WHAT'S NEW FOR KOSSAN
---------------------
1. Run Depreciation
   - About 4x faster. Runs in the background with a progress window (assets done / total,
     errors, time left, Stop, "Run in Background") and a summary with a searchable error
     list and CSV download.
   - Filters for Plant, Project Code, Department, Cost Centre D3-D5 and Area Code / Indicators.
   - While depreciation runs, posting / cancelling documents in that month, importing assets /
     transactions and a second run are blocked with a message.
   - "Missing depreciation" check: corrected but turned OFF - Run Depreciation does not stop an asset
     because an earlier month has no depreciation (same as before V6).
   - "Last Run Result" button: shows how the last run ended, also after the user closed the portal
     during "Run in Background". While a run is going, opening the Depreciation Widget shows the progress.
   - Each asset is saved completely or not at all: if the SQL connection is lost or the SQL process is
     killed during a run, that asset is rolled back (no half journal). The run reconnects by itself
     (3 tries); if the database stays unreachable it stops with "Database connection lost after X of Y".
   - Continue: a stopped / interrupted run shows "Continue (n)" - it runs the same period for the assets
     not processed yet and the ones with errors only. "Re-run Errors (n)" for a run that finished with errors.
2. Posting Widget: Preview / Post filter by Plant and Project Code / Department / Cost Centre D3-D5.
3. Data Import (Excel / CSV) for F/A Class, Group, Master, Indicator, Location and all transactions,
   with "Run Simulation" and a result summary window.
   Fixed Asset Master import also takes the Referenced Documents (Kossan):
     - "Download Template" gives a .zip: "Fixed Asset Master.xlsx" (one row per asset, with an extra
       column "Import Doc No.") and "Fixed Asset Master - Referenced Documents (optional).xlsx".
     - Give each asset that has documents a key in "Import Doc No." (e.g. A1). In the Referenced
       Documents file put that key on every document row of that asset.
     - Import: asset file as "Header File", Referenced Documents file as "Lines File".
       Assets without documents: leave "Import Doc No." blank. The asset file alone still works.
   New "Import Mode" for master data (Class, Group, Indicator, Location, Fixed Asset Master):
     - Add New: every row is a new record (as before).
     - Update Existing: each row finds the record by its code (F/A Code, ...) and changes only the
       columns that are filled in (empty cells keep the current value). Fields locked on the asset
       screen (e.g. cost / dates of an asset with posted transactions) cannot be changed.
       Fixed Asset Master: Referenced Documents in the Lines File are ADDED to the asset's existing
       documents (nothing is deleted). An asset row with only F/A Code + Import Doc No. just adds documents.
4. Duplicate (Fixed Asset Master) also copies the asset's Referenced Documents.
5. Password Administration (password rules, expiry, lock after failed logons).
   Unlock: Profile > Staff > open the user > Edit > untick "Locked" > Save.
6. Confirmation popups, Crystal report viewer no longer moves right on Next Page.
7. Reset Database also clears the depreciation run log (history, asset lists, error lists).
8. General Settings: new "Project" caption (above Cost Centre D1). The patch sets it to "Plant".
   All captions (Plant, Project Code, Department, Area Code, ...) can now be changed in
   General Settings without a program change; "Plant" gives "Plant", "Plant From", "Plant To".
9. Earlier standard enhancements (V1-V5) that Kossan did not have yet, e.g. Company Setup captions
   for Cost Centres / Indicators, quantity decimals, disposal options, Status on the asset screen.
   The "Advanced" button on the asset screen is replaced by the standard layout.
10. Transaction documents (Write Off ... Revalue Residual Value): Document No. is now always saved.
   Before, it could be stored as 0 (the screen still showed the number) and "Save and Close" could show
   "Cannot access a disposed object". Imported transactions also get their Document No. now.
   Documents already saved with 0: run "Optional - Repair Document No 0.sql" (lists first, then
   repairs), or open the document > Edit > Save and Close.
11. Location quantity (FTS11FAM1): cancelling a Write Off / Disposal / Correction Out / Transferred Out /
   Reclassed Out / Move with SEVERAL assets now puts the quantity back for every asset (before, only one).
   An asset missing its quantity got no journal line from later documents (e.g. Adjust Acc. Depr), so
   they did not show in its Trans. Log. Repair existing cases with "Optional - Repair location quantity
   (FTS11FAM1).sql" (lists first), then cancel and re-enter those documents.
12. Quantities with decimals (e.g. 0.5): the asset's current quantity (SQuantity) is stored with decimals
   (part 6c). On databases where it was a whole number, an asset with 0.5 left showed 0 - Run Depreciation
   skipped it and it could not be picked on Write Off / Disposal / Correction / Transfer / Reclass lines.
   Older Kossan databases usually have it with decimals already; then part 6c changes nothing.
   To enter quantities with decimals, set General Settings > Quantity Decimals to 1 or more.
13. Location codes longer than 8 characters (e.g. 4F-OF0001): saving or importing an asset at such a location
   failed with "String or binary data would be truncated ... table FTS11FAM1, column 'Location'" (only 8
   characters were kept there). Depreciation and transaction journals also cut the code to 8 characters
   without an error. Part 6d allows 100 characters everywhere, and the Location screen now accepts codes up
   to 100 characters (was 8). The location code is not sent to SAP.
14. Data Import checks the length of every text value against the database column before saving: a value that
   is too long now shows e.g. "U_FAName: '...' is too long (150 characters) - maximum 100 characters" for
   that row, instead of SQL's "String or binary data would be truncated".


HOW TO INSTALL
--------------
Do it outside office hours. Nobody should be using the Fixed Asset system.

Step 1 - Backup
   a. Back up every Kossan company FA database (FA_xxx). FA_COMMON is not changed.
   b. Copy the whole IIS Fixed Asset folder to a backup folder (program, Web.config, reports).

Step 2 - Optional: check for missing depreciation (read-only, every company FA database)
   The check is OFF in Run Depreciation, so this step is only to find gaps if you want to fill them.
   a. Open "Optional - Check missing depreciation before patch (read-only).sql" in SSMS.
   b. Set @Before to the first day of the next month to be depreciated (e.g. '2026-12-01').
   c. Execute on the company database. It changes nothing.
   d. Assets listed have a month without depreciation. Run depreciation for those month(s)
      if the client wants them filled.

Step 3 - Database patch (every Kossan company FA database)
   a. Open "Run this Script at your FA DB to patch.sql" in SSMS.
   b. Select the company FA database (NOT FA_COMMON, NOT the SAP database).
   c. Execute (F5). The last result row must show OK in every column (0 to 9).
   Notes:
   - Safe to run again.
   - Messages you may see on the first run (normal):
       "SBO_SP_PostTransactionNotice replaced with the standard version" - needed for the new
         audit columns. If Kossan's server copy has extra changes, merge them back from Step 1.
       "sp_FTS11_RegenerateView updated" - G/L account lists now show all postable accounts.
         Open Company Setup and Save once to refresh the account lists.
   - Kossan database already patched with V6 before: run the whole script again (adds parts 6b, 6c and 6d and turns
     the missing depreciation check off), then "Optional - Repair Document No 0.sql" and
     "Optional - Repair location quantity (FTS11FAM1).sql" (both list first).
   - Part 9 sets the Company Setup captions Plant / Project Code / Department / Area Code (only where
     the caption is blank or still the standard name). Other captions can be changed in Company Setup.

Step 4 - Program files
   a. Stop the Fixed Asset site in IIS (or its Application Pool).
   b. Copy everything inside "Copy and Replace Files inside this folder to IIS Fixed Asset bin folder"
      into the site's bin folder and replace (21 files, incl. log4net.dll, Interop.SAPbobsCOM.dll,
      DevExpress.Web.Resources / Spreadsheet / Docs for the new screens).
   c. Copy everything inside "Copy and Replace Files inside this folder to IIS Fixed Asset main folder"
      into the site's main folder (with Default.aspx, Login.aspx, Web.config) and replace:
      Default.aspx, Reports.aspx, MainScreenTemplate.ascx, DeprnProgress.aspx, ImportResult.aspx,
      ImportDownload.ashx and the crystalreportviewers13 sub-folder.
   d. Report file: "FAReports (...)\fts11report_label.rpt" is the updated F/A Label report. Copy it
      only into the folder this server uses for reports (Company Setup report path), after
      backing up the old one. Kossan's own reports (F/A Listing with Components, F/A Listing -
      Details) are not in this patch - keep the ones on the server.
   e. Do NOT replace Web.config. Edit it as in Step 5.
   f. Recommended: IIS Manager > Application Pools > the Fixed Asset pool > Advanced Settings >
      Idle Time-out (minutes) = 0 (default 20). IIS stops an idle site after 20 minutes without users,
      which could cut off a long depreciation run in the background (if so: Last Run Result > Continue).

Step 5 - Web.config (edit, do not replace; keep the server's connection string)
   a. In <configSections> <sectionGroup name="devExpress"> add:
        <section name="errors" type="DevExpress.Web.ErrorsConfigurationSection, DevExpress.Web.v19.2, Version=19.2.9.0, Culture=neutral, PublicKeyToken=b88d1754d700e49a" requirePermission="false" />
   b. In <devExpress> (after </resources>) add:
        <errors callbackErrorRedirectUrl="" />
   c. In <appSettings> add (use "https" if the site runs on https):
        <add key="HTTPSecure" value="http" />
      REQUIRED - without it Fixed Asset Reports / Posting preview cannot open the report window.
   d. In <system.webServer> <handlers>, as the FIRST line inside <handlers>, add:
        <remove name="CrystalImageHandler.aspx_GET" />
   e. In <system.web> <compilation> <assemblies> add:
        <add assembly="log4net, Version=1.2.10.0, Culture=neutral, PublicKeyToken=692FBEA5521E1304" />
   f. Save and start the site / Application Pool again.

Step 6 - Test (log in to a Kossan company)
   [ ] Log in works (a "Connection Error" means Step 3 was not run on that database).
   [ ] Fixed Asset Master: open an asset > Categorization shows Plant / Project Code / Department /
       Area Code; Referenced Document and Component tabs show.
   [ ] Fixed Asset Reports > F/A Listing > Preview opens; Next Page does not move the report.
   [ ] Posting Widget > Preview (do not click Post unless the client wants to post).
   [ ] Depreciation Widget > Run Depreciation on the next month (or a test copy): progress window,
       then summary. Then "Last Run Result" shows that summary again.
   [ ] Data Import > Write Off > Run Simulation with a small file.
   [ ] Fixed Asset Master > open an asset with Referenced Documents > Duplicate: the new asset's
       Referenced Document tab shows the same documents (Cancel if you do not want to keep it).


TESTED (23/11/2026, on a copy of FA_NewIQ / NewIQ_Live)
------------------------------------------------------
Log in, asset screen and tabs, captions, Depreciation Widget run (2,431 assets, 8 s), Posting Widget
preview, Data Import simulation, F/A Listing report, new Disposal form, database script twice,
Duplicate with Referenced Documents (saved, 3 of 3 copied), asset import with Referenced Documents
(simulation with errors, real import: 2 / 0 / 1 documents), template download (.zip, 2 files).
Not tested: Post to SAP, real import, Kossan's own server-only reports.
01/12/2026, on a copy of FA_NewIQ: Update Existing for Fixed Asset Master (name changed; 2 Referenced
Documents added to an asset that had 4 -> 6, other documents kept). Depreciation run recovery
(kill / lost connection, Continue) tested on the standard program with 9,700 assets.


IF SOMETHING GOES WRONG
-----------------------
- Program: stop the site, copy the backed-up IIS folder back (incl. Web.config), start the site.
- Database: restore the backup from Step 1.


FILES IN THIS PATCH
-------------------
Run this Script at your FA DB to patch.sql                   - database patch (parts 0-9, 6b-6d in one file)
Optional - Check missing depreciation before patch (read-only).sql
Optional - Turn off missing depreciation check.sql            - for databases patched with V6 before 04/12/2026
Optional - Repair Document No 0.sql                          - sets Document No. = DocEntry where it is 0 (lists first)
Optional - Repair location quantity (FTS11FAM1).sql          - rebuilds wrong location quantities from the journal (lists first)
Copy and Replace Files ... bin folder\                       - program DLLs (Kossan V6 build)
Copy and Replace Files ... main folder\                      - pages, crystalreportviewers13, F/A Label report
