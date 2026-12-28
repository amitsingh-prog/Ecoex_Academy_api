/* 10 of 11 - Save and Final Save for course page details
   New column: tb_CourseDetails.DraftJson
   Safe to run again. Run the files in number order. No existing row is changed.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 10_course_details_draft.sql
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
-- "Save" keeps the course page text here; "Final Save" moves it into the columns the user site reads.
IF OBJECT_ID('dbo.tb_CourseDetails') IS NULL
    THROW 50001, 'tb_CourseDetails is missing. Run 05_course_details.sql first.', 1;

IF COL_LENGTH('dbo.tb_CourseDetails', 'DraftJson') IS NULL
    ALTER TABLE dbo.tb_CourseDetails ADD DraftJson nvarchar(max) NULL;
GO
SET NOEXEC OFF;
