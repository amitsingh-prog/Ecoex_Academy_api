/* UNDO 8 - Email footer and unsubscribe
   THIS DELETES DATA. Back up the database first.
   Run the rollback files from the highest number down.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 08_email_footer_rollback.sql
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
  Removes what 08_email_footer.sql added: the footer settings, the unsubscribe list and the saved email blocks.
  Use it together with the old API.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i rollback\08_email_footer_rollback.sql
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_EmailFooter') IS NOT NULL DROP TABLE dbo.tb_EmailFooter;
IF OBJECT_ID('dbo.tb_EmailUnsubscribes') IS NOT NULL DROP TABLE dbo.tb_EmailUnsubscribes;
IF COL_LENGTH('dbo.tb_Webinars', 'BodyBlocks') IS NOT NULL ALTER TABLE dbo.tb_Webinars DROP COLUMN BodyBlocks;
IF OBJECT_ID('dbo.tb_RolePermissions') IS NOT NULL DELETE FROM dbo.tb_RolePermissions WHERE Module = 'emailfooter';
IF OBJECT_ID('dbo.tb_UserPermissions') IS NOT NULL DELETE FROM dbo.tb_UserPermissions WHERE Module = 'emailfooter';

COMMIT;
PRINT 'Done: the email footer tables, column and permissions are removed.';
GO
SET NOEXEC OFF;
