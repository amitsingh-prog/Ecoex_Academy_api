/* UNDO 6 - Old price of a course
   THIS DELETES DATA. Back up the database first.
   Run the rollback files from the highest number down.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 06_course_old_price_rollback.sql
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
  Removes tb_Courses.OldPrice, and with it the old prices typed in. Use it together with the old API.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i rollback\06_course_old_price_rollback.sql
*/
SET NOCOUNT ON;

IF COL_LENGTH('dbo.tb_Courses', 'OldPrice') IS NOT NULL
    ALTER TABLE dbo.tb_Courses DROP COLUMN OldPrice;

PRINT 'Done: the OldPrice column is removed.';
GO
SET NOEXEC OFF;
