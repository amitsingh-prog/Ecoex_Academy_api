/*
  Removes tb_Courses.OldPrice, and with it the old prices typed in. Use it together with the old API.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i course_old_price_rollback.sql
*/
SET NOCOUNT ON;

IF COL_LENGTH('dbo.tb_Courses', 'OldPrice') IS NOT NULL
    ALTER TABLE dbo.tb_Courses DROP COLUMN OldPrice;

PRINT 'Done: the OldPrice column is removed.';
