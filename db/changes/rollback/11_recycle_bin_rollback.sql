/* UNDO 11 - Recycle Bin
   THIS DELETES DATA. Back up the database first.
   Run the rollback files from the highest number down.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 11_recycle_bin_rollback.sql
         (or open it in SSMS, pick the Academy database, and press Execute)
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET QUOTED_IDENTIFIER ON;
GO
-- Stop here if this is not the Academy database.
IF OBJECT_ID('dbo.tb_Users') IS NULL OR OBJECT_ID('dbo.tb_Courses') IS NULL OR OBJECT_ID('dbo.tb_AdminUsers') IS NULL
BEGIN
    RAISERROR('This is not the Academy database. Nothing was changed.', 16, 1);
    SET NOEXEC ON;
END
GO
-- WARNING: everything in the Recycle Bin is lost for good. Stop the API first.
IF OBJECT_ID('dbo.tb_RecycleBin') IS NOT NULL
    DROP TABLE dbo.tb_RecycleBin;
GO
SET NOEXEC OFF;
