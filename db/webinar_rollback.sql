/*
  Removes the webinar tables, and with them every saved webinar and its sent status. Use it together with the old API.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i webinar_rollback.sql
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_WebinarRecipients') IS NOT NULL DROP TABLE dbo.tb_WebinarRecipients;
IF OBJECT_ID('dbo.tb_Webinars') IS NOT NULL DROP TABLE dbo.tb_Webinars;
DELETE FROM dbo.tb_RolePermissions WHERE Module = 'webinars';
DELETE FROM dbo.tb_UserPermissions WHERE Module = 'webinars';

COMMIT;
PRINT 'Done: the webinar tables and permissions are removed.';
