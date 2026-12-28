/* UNDO 3 - Roles and permissions
   THIS DELETES DATA. Back up the database first.
   Run the rollback files from the highest number down.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 03_rbac_rollback.sql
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
  Undoes 03_rbac.sql. Deploy the previous API first.
  Removes roles and permissions only; admin accounts and their passwords stay.
  Accounts that were switched off can sign in again afterwards.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF COL_LENGTH('dbo.tb_AdminUsers', 'RoleId') IS NOT NULL
    ALTER TABLE dbo.tb_AdminUsers DROP CONSTRAINT FK_AdminUsers_Role, DF_AdminUsers_IsActive;
IF COL_LENGTH('dbo.tb_AdminUsers', 'RoleId') IS NOT NULL
    ALTER TABLE dbo.tb_AdminUsers DROP COLUMN RoleId, IsActive;

IF OBJECT_ID('dbo.tb_UserPermissions') IS NOT NULL DROP TABLE dbo.tb_UserPermissions;
IF OBJECT_ID('dbo.tb_RolePermissions') IS NOT NULL DROP TABLE dbo.tb_RolePermissions;
IF OBJECT_ID('dbo.tb_Roles') IS NOT NULL DROP TABLE dbo.tb_Roles;

COMMIT TRANSACTION;
GO
SET NOEXEC OFF;
