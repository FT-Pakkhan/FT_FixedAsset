/* =====================================================================================
   Fast Track Fixed Asset - turn OFF the "Missing depreciation on ..." check
   -------------------------------------------------------------------------------------
   Run on the company FA database (NOT FA_COMMON, NOT the SAP database). Safe to run again.

   After this, Run Depreciation no longer stops an asset because an earlier month has no
   depreciation. It calculates the selected period(s) as before V6 (the missing months are NOT
   filled in automatically - run depreciation for those months if they are needed).

   Only sp_FTS11_GenerateDeprn is changed (one line); the rest of the procedure is kept.
   To turn the check on again: run "Run this Script at your FA DB to patch.sql" part 6 from an
   earlier copy, or in SSMS > sp_FTS11_GenerateDeprn > Modify, remove "1 = 0 AND " from that line.
   ===================================================================================== */
SET NOCOUNT ON;
IF OBJECT_ID('dbo.sp_FTS11_GenerateDeprn') IS NULL OR OBJECT_ID('dbo.FTS11OFAM') IS NULL
BEGIN
    RAISERROR('This is not a Fixed Asset company database (sp_FTS11_GenerateDeprn / FTS11OFAM not found). Nothing was changed.', 16, 1);
    SET NOEXEC ON;
END
GO

DECLARE @def NVARCHAR(MAX) = OBJECT_DEFINITION(OBJECT_ID('dbo.sp_FTS11_GenerateDeprn'));
DECLARE @find NVARCHAR(200) = N'IF EXISTS (SELECT 1 FROM FTS11OFAM WHERE DocEntry = @FAKey AND U_EffDate < @PrdBegin)';
DECLARE @off  NVARCHAR(400) = N'IF 1 = 0 AND EXISTS (SELECT 1 FROM FTS11OFAM WHERE DocEntry = @FAKey AND U_EffDate < @PrdBegin)  -- missing depreciation check turned OFF';

IF CHARINDEX(N'missing depreciation check turned OFF', @def) > 0
    PRINT DB_NAME() + ': the missing depreciation check is already OFF. Nothing changed.';
ELSE IF CHARINDEX(@find, @def) = 0
    PRINT DB_NAME() + ': NOT changed - the check line was not found (sp_FTS11_GenerateDeprn is not the V6 version). ' +
          'Before V6 the check did not stop any asset, so nothing needs to be turned off.';
ELSE
BEGIN
    SET @def = STUFF(@def, CHARINDEX(@find, @def), LEN(@find), @off);
    SET @def = STUFF(@def, PATINDEX('%CREATE PROC%', @def), LEN('CREATE'), 'ALTER');
    BEGIN TRY
        EXEC (@def);
        PRINT DB_NAME() + ': missing depreciation check turned OFF.';
    END TRY
    BEGIN CATCH
        PRINT DB_NAME() + ': NOT changed (' + ERROR_MESSAGE() + ').';
    END CATCH
END
GO

SELECT DB_NAME() AS [Database],
       CASE WHEN OBJECT_DEFINITION(OBJECT_ID('dbo.sp_FTS11_GenerateDeprn')) LIKE '%missing depreciation check turned OFF%'
            THEN 'OFF' ELSE 'still ON (see messages)' END AS [Missing Depreciation Check];
GO
SET NOEXEC OFF;
GO
