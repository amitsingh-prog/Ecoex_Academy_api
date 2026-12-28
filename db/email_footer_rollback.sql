/*
  Removes what email_footer.sql added: the footer settings, the unsubscribe list and the saved email blocks.
  Use it together with the old API.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i email_footer_rollback.sql
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_EmailFooter') IS NOT NULL DROP TABLE dbo.tb_EmailFooter;
IF OBJECT_ID('dbo.tb_EmailUnsubscribes') IS NOT NULL DROP TABLE dbo.tb_EmailUnsubscribes;
IF COL_LENGTH('dbo.tb_Webinars', 'BodyBlocks') IS NOT NULL ALTER TABLE dbo.tb_Webinars DROP COLUMN BodyBlocks;
DELETE FROM dbo.tb_RolePermissions WHERE Module = 'emailfooter';
DELETE FROM dbo.tb_UserPermissions WHERE Module = 'emailfooter';

COMMIT;
PRINT 'Done: the email footer tables, column and permissions are removed.';
