/* 6 of 9 - Old price of a course
   New column: tb_Courses.OldPrice
   Safe to run again. Run the files in number order.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 06_course_old_price.sql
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
  Adds the optional old price of a course: tb_Courses.OldPrice.
  The user site shows it crossed out next to the price. Nothing is charged from it.
  Run it before starting the new API. Safe to run twice. Undo with rollback\06_course_old_price_rollback.sql.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i 06_course_old_price.sql
*/
SET NOCOUNT ON;

IF COL_LENGTH('dbo.tb_Courses', 'OldPrice') IS NULL
    ALTER TABLE dbo.tb_Courses ADD OldPrice decimal(10, 2) NULL;

PRINT 'Done: tb_Courses has the OldPrice column.';
GO
SET NOEXEC OFF;
