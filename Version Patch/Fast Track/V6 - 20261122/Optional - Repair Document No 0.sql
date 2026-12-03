/* =====================================================================================
   Fast Track Fixed Asset - repair transaction documents saved with Document No. 0
   -------------------------------------------------------------------------------------
   Run on the company FA database (NOT FA_COMMON, NOT the SAP database). Safe to run again.

   Cause (fixed in the program on 04/12/2026): the Document No. was set after the screen closed
   ("Cannot access a disposed object" on Save and Close), and Data Import did not set it.
   The program always uses Document No. = DocEntry, so this sets exactly that, ONLY where the
   Document No. is 0 or empty. Documents that already have a number are not touched.

   1. Run it once with @Apply = 0 (default): it only LISTS the documents that would change.
   2. Back up the database, set @Apply = 1, run again.
   ===================================================================================== */
SET NOCOUNT ON;
DECLARE @Apply BIT = 0;          -- 0 = list only, 1 = repair

IF OBJECT_ID('dbo.FTS11T0201') IS NULL OR OBJECT_ID('dbo.FTS11OFAM') IS NULL
BEGIN
    RAISERROR('This is not a Fixed Asset company database. Nothing was changed.', 16, 1);
    RETURN;
END

DECLARE @list TABLE (Doc NVARCHAR(30), Tbl SYSNAME, DocEntry INT, DocDate DATETIME, CreateDate DATETIME, CreateBy NVARCHAR(100));
DECLARE @t SYSNAME, @name NVARCHAR(30), @sql NVARCHAR(MAX);
DECLARE c CURSOR LOCAL FAST_FORWARD FOR
    SELECT T, N FROM (VALUES ('FTS11T0201','Write Off'), ('FTS11T0202','Disposal'), ('FTS11T0203','Correction Out'),
                             ('FTS11T0204','Transferred Out'), ('FTS11T0205','Reclassed Out'), ('FTS11T0301','Review Useful Life'),
                             ('FTS11T0302','Revalue Cost'), ('FTS11T0303','Adjust Acc. Depr'), ('FTS11T0304','Move'),
                             ('FTS11T0305','Revalue Residual Value')) v(T, N)
    WHERE OBJECT_ID('dbo.' + T) IS NOT NULL;
OPEN c; FETCH c INTO @t, @name;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @sql = N'SELECT @n, @t, DocEntry, U_DocDate, CreateDate, U_CreateBy FROM dbo.' + QUOTENAME(@t) + N' WHERE ISNULL(DocNum, 0) = 0';
    INSERT @list EXEC sp_executesql @sql, N'@n NVARCHAR(30), @t SYSNAME', @name, @t;
    FETCH c INTO @t, @name;
END
CLOSE c; DEALLOCATE c;

DECLARE @cnt INT = (SELECT COUNT(*) FROM @list);

SELECT Doc AS [Document], DocEntry AS [DocEntry = new Document No.], CONVERT(char(10), DocDate, 103) AS [Document Date],
       CONVERT(char(16), CreateDate, 120) AS [Created], CreateBy AS [Created By]
FROM @list ORDER BY Doc, DocEntry;

IF @Apply = 0
BEGIN
    PRINT DB_NAME() + ': ' + CAST(@cnt AS NVARCHAR(10)) + ' document(s) with Document No. 0 listed. Nothing changed (@Apply = 0).';
    RETURN;
END

BEGIN TRY
    BEGIN TRAN;
    DECLARE c2 CURSOR LOCAL FAST_FORWARD FOR SELECT DISTINCT Tbl FROM @list;
    OPEN c2; FETCH c2 INTO @t;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @sql = N'UPDATE dbo.' + QUOTENAME(@t) + N' SET DocNum = DocEntry WHERE ISNULL(DocNum, 0) = 0';
        EXEC (@sql);
        FETCH c2 INTO @t;
    END
    CLOSE c2; DEALLOCATE c2;
    COMMIT;
    PRINT DB_NAME() + ': ' + CAST(@cnt AS NVARCHAR(10)) + ' document(s) repaired (Document No. = DocEntry).';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK;
    PRINT DB_NAME() + ': NOT changed (' + ERROR_MESSAGE() + ').';
END CATCH
