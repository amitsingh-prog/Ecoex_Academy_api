/* UNDO 7 - Webinar menu
   THIS DELETES DATA. Back up the database first.
   Run the rollback files from the highest number down.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 07_webinar_rollback.sql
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
  Removes the webinar tables, and with them every saved webinar and its sent status. Use it together with the old API.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i rollback\07_webinar_rollback.sql
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_WebinarRecipients') IS NOT NULL DROP TABLE dbo.tb_WebinarRecipients;
IF OBJECT_ID('dbo.tb_Webinars') IS NOT NULL DROP TABLE dbo.tb_Webinars;
IF OBJECT_ID('dbo.tb_RolePermissions') IS NOT NULL DELETE FROM dbo.tb_RolePermissions WHERE Module = 'webinars';
IF OBJECT_ID('dbo.tb_UserPermissions') IS NOT NULL DELETE FROM dbo.tb_UserPermissions WHERE Module = 'webinars';

COMMIT;
PRINT 'Done: the webinar tables and permissions are removed.';
GO
SET NOEXEC OFF;
