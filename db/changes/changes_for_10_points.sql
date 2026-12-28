/* Database changes for the 10 changes of 28 Dec 2026, in one file.
   Only two of them need the database:
     Point 2, Final Save   - new column tb_CourseDetails.DraftJson
     Point 3, Recycle Bin  - new table tb_RecycleBin
   It is 10_course_details_draft.sql and 11_recycle_bin.sql together.
   Safe to run again. No existing row is changed or deleted.
   Back up the database first, and stop the API while it runs.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i changes_for_10_points.sql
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
-- Point 2: "Save" keeps the course page text here; "Final Save" moves it into the columns the user site reads.
IF OBJECT_ID('dbo.tb_CourseDetails') IS NULL
    THROW 50001, 'tb_CourseDetails is missing. Run 05_course_details.sql first.', 1;

IF COL_LENGTH('dbo.tb_CourseDetails', 'DraftJson') IS NULL
    ALTER TABLE dbo.tb_CourseDetails ADD DraftJson nvarchar(max) NULL;
GO
-- Point 3: deleted records that can still be restored.
IF OBJECT_ID('dbo.tb_RecycleBin') IS NULL
    CREATE TABLE dbo.tb_RecycleBin (
        Id        int IDENTITY(1,1) NOT NULL CONSTRAINT PK_tb_RecycleBin PRIMARY KEY,
        ItemType  nvarchar(30)  NOT NULL,
        ItemId    int           NOT NULL,
        Title     nvarchar(300) NOT NULL,
        Data      nvarchar(max) NULL,      -- the deleted rows, as JSON
        DeletedBy nvarchar(256) NULL,
        DeletedAt datetime2     NOT NULL
    );
GO
-- Result: both should say OK
SELECT x.Item, CASE WHEN x.Found IS NULL THEN 'MISSING' ELSE 'OK' END AS Result
FROM (VALUES
    ('column tb_CourseDetails.DraftJson', COL_LENGTH('dbo.tb_CourseDetails', 'DraftJson')),
    ('table tb_RecycleBin',               OBJECT_ID('dbo.tb_RecycleBin'))
) AS x(Item, Found);
GO
SET NOEXEC OFF;
