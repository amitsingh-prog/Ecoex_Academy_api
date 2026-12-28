-- Undoes interested_courses.sql. Stop the API first.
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
