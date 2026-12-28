/* 4 of 9 - Activity log
   New table: tb_ActivityLog (with a trigger that makes it read-only)
   Safe to run again. Run the files in number order.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 04_activity.sql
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
  Activity log. Run after 03_rbac.sql, before starting the new API.
  Safe to run again. It only adds one table; no existing data is changed.

    tb_ActivityLog   who did what, when, from where, and whether it worked

  A trigger refuses UPDATE and DELETE, so entries cannot be changed once written.
  Only the Super Admin can read the log until they give someone "Activity Log: view".
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_ActivityLog') IS NULL
BEGIN
    CREATE TABLE dbo.tb_ActivityLog (
        ActivityId    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ActivityLog PRIMARY KEY,
        OccurredAtUtc datetime2 NOT NULL CONSTRAINT DF_ActivityLog_Time DEFAULT SYSUTCDATETIME(),
        ActorType     nvarchar(10)  NOT NULL,   -- Staff, Learner, Anonymous, System
        ActorId       int           NULL,       -- no foreign key: history survives deletes
        ActorEmail    nvarchar(190) NULL,
        RoleName      nvarchar(50)  NULL,
        Action        nvarchar(40)  NOT NULL,
        Module        nvarchar(50)  NOT NULL,
        RecordType    nvarchar(60)  NULL,
        RecordId      nvarchar(100) NULL,
        OldValues     nvarchar(max) NULL,
        NewValues     nvarchar(max) NULL,
        Success       bit NOT NULL,
        Detail        nvarchar(500) NULL,
        IpAddress     nvarchar(45)  NULL
    );

    CREATE INDEX IX_ActivityLog_Time   ON dbo.tb_ActivityLog(OccurredAtUtc DESC);
    CREATE INDEX IX_ActivityLog_Actor  ON dbo.tb_ActivityLog(ActorEmail, OccurredAtUtc DESC);
    CREATE INDEX IX_ActivityLog_Module ON dbo.tb_ActivityLog(Module, OccurredAtUtc DESC);
END

IF OBJECT_ID('dbo.trg_ActivityLog_ReadOnly') IS NULL
    EXEC (N'
        CREATE TRIGGER dbo.trg_ActivityLog_ReadOnly ON dbo.tb_ActivityLog
        INSTEAD OF UPDATE, DELETE
        AS
        BEGIN
            THROW 50002, ''The activity log is read-only.'', 1;
        END');

COMMIT TRANSACTION;
GO
SET NOEXEC OFF;
