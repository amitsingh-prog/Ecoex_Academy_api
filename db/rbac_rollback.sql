/*
  Undoes db/rbac.sql. Deploy the previous API first.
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
