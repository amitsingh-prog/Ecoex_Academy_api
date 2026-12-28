/*
  Adds the optional old price of a course: tb_Courses.OldPrice.
  The user site shows it crossed out next to the price. Nothing is charged from it.
  Run it before starting the new API. Safe to run twice. Undo with course_old_price_rollback.sql.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i course_old_price.sql
*/
SET NOCOUNT ON;

IF COL_LENGTH('dbo.tb_Courses', 'OldPrice') IS NULL
    ALTER TABLE dbo.tb_Courses ADD OldPrice decimal(10, 2) NULL;

PRINT 'Done: tb_Courses has the OldPrice column.';
