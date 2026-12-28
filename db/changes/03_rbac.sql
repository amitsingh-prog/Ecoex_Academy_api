/* 3 of 9 - Roles and permissions
   New tables: tb_Roles, tb_RolePermissions, tb_UserPermissions
   New columns: tb_AdminUsers.RoleId, tb_AdminUsers.IsActive
   Data: adds the Super Admin and Admin roles and gives every admin one of them
   Safe to run again. Run the files in number order.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 03_rbac.sql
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
  Roles and permissions for the Admin panel.

  Run once BEFORE starting the new API, or existing admins are refused.
  Safe to run again. It only adds tables and two columns; no existing data is changed or removed.

    tb_Roles             so the Super Admin can add roles
    tb_RolePermissions   what each role may do
    tb_UserPermissions   one account allowed or refused something its role says otherwise
    tb_AdminUsers        RoleId (which role) and IsActive (switch an account off without deleting it)

  Existing admins get the "Admin" role, which can do everything they can do today.
  info@ecoex.market becomes Super Admin. No password is created or changed.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.tb_AdminUsers WHERE Email = N'info@ecoex.market')
    THROW 50001, 'info@ecoex.market is not in tb_AdminUsers. Create that admin first, then run this script again.', 1;

DECLARE @firstRun bit = CASE WHEN COL_LENGTH('dbo.tb_AdminUsers', 'RoleId') IS NULL THEN 1 ELSE 0 END;

IF OBJECT_ID('dbo.tb_Roles') IS NULL
    CREATE TABLE dbo.tb_Roles (
        RoleId   int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Roles PRIMARY KEY,
        Name     nvarchar(50) NOT NULL CONSTRAINT UQ_Roles_Name UNIQUE,
        IsSystem bit NOT NULL CONSTRAINT DF_Roles_IsSystem DEFAULT 0
    );

IF OBJECT_ID('dbo.tb_RolePermissions') IS NULL
    CREATE TABLE dbo.tb_RolePermissions (
        RoleId int NOT NULL CONSTRAINT FK_RolePermissions_Role REFERENCES dbo.tb_Roles(RoleId),
        Module nvarchar(50) NOT NULL,
        Action nvarchar(10) NOT NULL,
        CONSTRAINT PK_RolePermissions PRIMARY KEY (RoleId, Module, Action)
    );

IF OBJECT_ID('dbo.tb_UserPermissions') IS NULL
    CREATE TABLE dbo.tb_UserPermissions (
        AdminUserId int NOT NULL CONSTRAINT FK_UserPermissions_Admin REFERENCES dbo.tb_AdminUsers(AdminUserId),
        Module      nvarchar(50) NOT NULL,
        Action      nvarchar(10) NOT NULL,
        IsAllowed   bit NOT NULL,
        CONSTRAINT PK_UserPermissions PRIMARY KEY (AdminUserId, Module, Action)
    );

IF @firstRun = 1
    ALTER TABLE dbo.tb_AdminUsers ADD
        RoleId   int NULL CONSTRAINT FK_AdminUsers_Role REFERENCES dbo.tb_Roles(RoleId),   -- NULL = no access
        IsActive bit NOT NULL CONSTRAINT DF_AdminUsers_IsActive DEFAULT 1;

IF NOT EXISTS (SELECT 1 FROM dbo.tb_Roles WHERE Name = N'Super Admin')
    INSERT dbo.tb_Roles (Name, IsSystem) VALUES (N'Super Admin', 1);   -- has everything; needs no permission rows

IF NOT EXISTS (SELECT 1 FROM dbo.tb_Roles WHERE Name = N'Admin')
BEGIN
    INSERT dbo.tb_Roles (Name, IsSystem) VALUES (N'Admin', 1);

    -- Only when the role is new, so running again does not give back what the Super Admin removed.
    INSERT dbo.tb_RolePermissions (RoleId, Module, Action)
    SELECT r.RoleId, p.Module, p.Action
    FROM dbo.tb_Roles r
    CROSS JOIN (VALUES
        ('dashboard','view'), ('dashboard','add'), ('dashboard','edit'), ('dashboard','export'),
        ('users','view'), ('users','add'), ('users','delete'), ('users','export'), ('users','send'),
        ('courses','view'), ('courses','add'), ('courses','edit'), ('courses','delete'),
        ('purchases','view'), ('purchases','add'), ('purchases','send'),
        ('payments','view'), ('payments','edit'),
        ('sessions','view'), ('sessions','add'), ('sessions','edit'), ('sessions','send'),
        ('reminders','view'), ('reminders','delete'), ('reminders','send'),
        ('certificates','send'),
        ('knowledge','view'), ('knowledge','add'), ('knowledge','edit'), ('knowledge','delete')
    ) AS p(Module, Action)
    WHERE r.Name = N'Admin';
END

-- EXEC, because the new columns do not exist yet when this batch is compiled.
IF @firstRun = 1
    EXEC (N'
        UPDATE dbo.tb_AdminUsers
        SET RoleId = (SELECT RoleId FROM dbo.tb_Roles WHERE Name = CASE WHEN Email = N''info@ecoex.market'' THEN N''Super Admin'' ELSE N''Admin'' END);
    ');

-- There must always be one Super Admin who can sign in.
EXEC (N'
    IF NOT EXISTS (SELECT 1 FROM dbo.tb_AdminUsers a JOIN dbo.tb_Roles r ON r.RoleId = a.RoleId
                   WHERE r.Name = N''Super Admin'' AND a.IsActive = 1)
        UPDATE dbo.tb_AdminUsers
        SET RoleId = (SELECT RoleId FROM dbo.tb_Roles WHERE Name = N''Super Admin''), IsActive = 1
        WHERE Email = N''info@ecoex.market'';
');

COMMIT TRANSACTION;
GO
SET NOEXEC OFF;
