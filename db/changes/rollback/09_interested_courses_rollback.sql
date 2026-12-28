/* UNDO 9 - Interested courses
   THIS DELETES DATA. Back up the database first.
   Run the rollback files from the highest number down.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 09_interested_courses_rollback.sql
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
-- Undoes 09_interested_courses.sql. Stop the API first.
-- WARNING: deletes everyone's recorded interest. Copy dbo.user_intrested_courses first if you need it.

IF OBJECT_ID('dbo.user_intrested_courses') IS NOT NULL
    DROP TABLE dbo.user_intrested_courses;

IF COL_LENGTH('dbo.tb_Courses', 'intrested') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.DF_tb_Courses_intrested') IS NOT NULL
        ALTER TABLE dbo.tb_Courses DROP CONSTRAINT DF_tb_Courses_intrested;
    EXEC (N'ALTER TABLE dbo.tb_Courses DROP COLUMN intrested;');
END

-- Permission rows given for the new page, if any.
IF OBJECT_ID('dbo.tb_RolePermissions') IS NOT NULL
    DELETE dbo.tb_RolePermissions WHERE Module = 'interests';
IF OBJECT_ID('dbo.tb_UserPermissions') IS NOT NULL
    DELETE dbo.tb_UserPermissions WHERE Module = 'interests';
GO
SET NOEXEC OFF;
