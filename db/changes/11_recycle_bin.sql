/* 11 of 11 - Recycle Bin
   New table: tb_RecycleBin
   Safe to run again. Run the files in number order. No existing table or row is changed.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 11_recycle_bin.sql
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
-- Deleted records that can still be restored.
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
SET NOEXEC OFF;
