/* =====================================================================================
   Fast Track Fixed Asset - repair the location quantity table (FTS11FAM1)
   -------------------------------------------------------------------------------------
   Run on the company FA database (NOT FA_COMMON, NOT the SAP database). Safe to run again.

   FTS11FAM1 holds each asset's quantity per location and is always rebuilt from the journal
   (FTS11JDT1, COST lines not cancelled). Before the 04/12/2026 patch, cancelling a Write Off /
   Disposal / Correction / Transfer / Reclass / Move with several assets updated only ONE of them.
   An asset missing from FTS11FAM1 gets no journal line from later documents (e.g. Adjust Acc. Depr,
   Revalue), so they do not show in the asset's Trans. Log.

   1. Run it with @Apply = 0 (default): it only LISTS the assets whose FTS11FAM1 differs from the journal.
   2. Back up the database, set @Apply = 1, run again: those assets are rebuilt from the journal
      (the same rule the program uses). Assets that are already right are not touched.
   3. Documents saved while an asset was missing (e.g. an Adjust Acc. Depr with no Trans. Log line):
      cancel them and enter them again after this repair.
   ===================================================================================== */
SET NOCOUNT ON;
DECLARE @Apply BIT = 0;          -- 0 = list only, 1 = repair

IF OBJECT_ID('dbo.FTS11FAM1') IS NULL OR OBJECT_ID('dbo.FTS11JDT1') IS NULL
BEGIN
    RAISERROR('This is not a Fixed Asset company database. Nothing was changed.', 16, 1);
    RETURN;
END

DECLARE @diff TABLE (FAKey INT, Location NVARCHAR(100), ShouldBe NUMERIC(19,6), InFAM1 NUMERIC(19,6));
;WITH J AS (
    SELECT FAKey, Location, SUM(Quantity) AS Qty FROM FTS11JDT1
    WHERE TransStatus <> 'C' AND AcctCat = 'COST'
    GROUP BY FAKey, Location HAVING SUM(Quantity) > 0)
INSERT @diff
SELECT ISNULL(J.FAKey, M.FAKey), ISNULL(J.Location, M.Location), J.Qty, M.Quantity
FROM J FULL JOIN FTS11FAM1 M ON M.FAKey = J.FAKey AND M.Location = J.Location
WHERE J.FAKey IS NULL OR M.FAKey IS NULL OR J.Qty <> M.Quantity;

DECLARE @assets INT = (SELECT COUNT(DISTINCT FAKey) FROM @diff);

SELECT F.U_FACode AS [F/A Code], F.U_FAName AS [F/A Name], D.Location,
       ISNULL(D.ShouldBe, 0) AS [Quantity per journal], ISNULL(D.InFAM1, 0) AS [Quantity in FTS11FAM1]
FROM @diff D LEFT JOIN FTS11OFAM F ON F.DocEntry = D.FAKey
ORDER BY F.U_FACode, D.Location;

IF @Apply = 0
BEGIN
    PRINT DB_NAME() + ': ' + CAST(@assets AS NVARCHAR(10)) + ' asset(s) with a wrong location quantity listed. Nothing changed (@Apply = 0).';
    RETURN;
END

BEGIN TRY
    BEGIN TRAN;
    DELETE M FROM FTS11FAM1 M WHERE M.FAKey IN (SELECT FAKey FROM @diff);
    INSERT INTO FTS11FAM1
    SELECT FAKey, Location, SUM(Quantity) FROM FTS11JDT1
    WHERE FAKey IN (SELECT FAKey FROM @diff) AND TransStatus <> 'C' AND AcctCat = 'COST'
    GROUP BY FAKey, Location HAVING SUM(Quantity) > 0;
    COMMIT;
    PRINT DB_NAME() + ': ' + CAST(@assets AS NVARCHAR(10)) + ' asset(s) repaired (location quantity rebuilt from the journal).';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK;
    PRINT DB_NAME() + ': NOT changed (' + ERROR_MESSAGE() + ').';
END CATCH
