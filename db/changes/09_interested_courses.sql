/* 9 of 9 - Interested courses
   New table: user_intrested_courses
   New column: tb_Courses.intrested
   Safe to run again. Run the files in number order.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 09_interested_courses.sql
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
-- "Interested" courses. Run once on the Academy database BEFORE starting the new API.
-- Safe to run again: each part is skipped when it is already there.

-- 1) tb_Courses.intrested: 1 = View Details and Enroll Now, 2 = Interested.
IF COL_LENGTH('dbo.tb_Courses', 'intrested') IS NULL
    ALTER TABLE dbo.tb_Courses ADD intrested int NOT NULL CONSTRAINT DF_tb_Courses_intrested DEFAULT 1;
ELSE IF EXISTS (SELECT 1 FROM sys.columns
                WHERE object_id = OBJECT_ID('dbo.tb_Courses') AND name = 'intrested' AND TYPE_NAME(user_type_id) <> 'int')
    THROW 50001, 'tb_Courses.intrested is not an int column. Do not start the new API until this is sorted out.', 1;

-- 2) Who asked about which course. One row per user and course.
IF OBJECT_ID('dbo.user_intrested_courses') IS NULL
    CREATE TABLE dbo.user_intrested_courses (
        id         int IDENTITY(1,1) NOT NULL CONSTRAINT PK_user_intrested_courses PRIMARY KEY,
        user_id    int NOT NULL CONSTRAINT FK_user_intrested_courses_user
                       REFERENCES dbo.tb_Users(UserId) ON DELETE CASCADE,
        course_id  int NOT NULL CONSTRAINT FK_user_intrested_courses_course
                       REFERENCES dbo.tb_Courses(CourseID),
        created_at datetime2 NOT NULL CONSTRAINT DF_user_intrested_courses_created DEFAULT SYSUTCDATETIME(),
        updated_at datetime2 NOT NULL CONSTRAINT DF_user_intrested_courses_updated DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_user_intrested_courses UNIQUE (user_id, course_id)
    );
GO
SET NOEXEC OFF;
