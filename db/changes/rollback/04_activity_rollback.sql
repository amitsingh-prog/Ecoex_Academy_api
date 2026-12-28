/* UNDO 4 - Activity log
   THIS DELETES DATA. Back up the database first.
   Run the rollback files from the highest number down.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 04_activity_rollback.sql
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
/*
  Removes the activity log. THE RECORDED HISTORY IS DELETED with it: export it first
  (Activity Log > Export Excel) or back up the table. Stop the API before running.
  No other table is touched.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_ActivityLog') IS NOT NULL
    DROP TABLE dbo.tb_ActivityLog;   -- its trigger and indexes go with it

COMMIT TRANSACTION;
GO
SET NOEXEC OFF;
