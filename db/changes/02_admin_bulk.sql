/* 2 of 9 - Sessions, reminders and mail status
   New tables: tb_CourseSessions, tb_ReminderSchedules, tb_EmailDispatches
   Safe to run again. Run the files in number order.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 02_admin_bulk.sql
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
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_CourseSessions') IS NULL
CREATE TABLE dbo.tb_CourseSessions (
    SessionId   int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CourseSessions PRIMARY KEY,
    CourseID    int NOT NULL CONSTRAINT FK_CourseSessions_Courses REFERENCES dbo.tb_Courses(CourseID),
    Title       nvarchar(200)  NOT NULL,
    StartAt     datetime2      NOT NULL,          -- India time, as printed in the email
    EndAt       datetime2      NOT NULL,
    ZoomLink    nvarchar(1000) NOT NULL,
    MeetingId   nvarchar(50)   NOT NULL,
    Passcode    nvarchar(100)  NOT NULL,
    ChatLink    nvarchar(1000) NULL,
    IsActive    bit NOT NULL CONSTRAINT DF_CourseSessions_IsActive DEFAULT 1,
    CreatedBy   nvarchar(256) NOT NULL,
    CreatedAt   datetime2 NOT NULL CONSTRAINT DF_CourseSessions_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedBy   nvarchar(256) NULL,
    UpdatedAt   datetime2 NULL
);

IF OBJECT_ID('dbo.tb_ReminderSchedules') IS NULL
CREATE TABLE dbo.tb_ReminderSchedules (
    ScheduleId    int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReminderSchedules PRIMARY KEY,
    SessionId     int NOT NULL CONSTRAINT FK_ReminderSchedules_Sessions REFERENCES dbo.tb_CourseSessions(SessionId),
    SendAtUtc     datetime2 NOT NULL,
    Status        nvarchar(20) NOT NULL CONSTRAINT DF_ReminderSchedules_Status DEFAULT 'Scheduled',
    HangfireJobId nvarchar(50) NULL,
    CreatedBy     nvarchar(256) NOT NULL,
    CreatedAt     datetime2 NOT NULL CONSTRAINT DF_ReminderSchedules_CreatedAt DEFAULT SYSUTCDATETIME(),
    CompletedAt   datetime2 NULL
);

IF OBJECT_ID('dbo.tb_EmailDispatches') IS NULL
CREATE TABLE dbo.tb_EmailDispatches (
    DispatchId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_EmailDispatches PRIMARY KEY,
    MailType   nvarchar(20) NOT NULL,             -- Welcome, Purchase, Zoom, Reminder
    UserId     int NOT NULL CONSTRAINT FK_EmailDispatches_Users REFERENCES dbo.tb_Users(UserId),
    OrderId    int NULL,
    SessionId  int NULL CONSTRAINT FK_EmailDispatches_Sessions REFERENCES dbo.tb_CourseSessions(SessionId),
    ScheduleId int NULL CONSTRAINT FK_EmailDispatches_Schedules REFERENCES dbo.tb_ReminderSchedules(ScheduleId),
    Status     nvarchar(20) NOT NULL CONSTRAINT DF_EmailDispatches_Status DEFAULT 'Queued',
    Response   nvarchar(1000) NULL,
    CreatedAt  datetime2 NOT NULL CONSTRAINT DF_EmailDispatches_CreatedAt DEFAULT SYSUTCDATETIME(),
    SentAt     datetime2 NULL
);

-- One Zoom mail per user per session, one reminder per user per schedule.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_EmailDispatches_Zoom' AND object_id = OBJECT_ID('dbo.tb_EmailDispatches'))
CREATE UNIQUE INDEX UX_EmailDispatches_Zoom ON dbo.tb_EmailDispatches(SessionId, UserId) WHERE MailType = 'Zoom';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_EmailDispatches_Reminder' AND object_id = OBJECT_ID('dbo.tb_EmailDispatches'))
CREATE UNIQUE INDEX UX_EmailDispatches_Reminder ON dbo.tb_EmailDispatches(ScheduleId, UserId) WHERE ScheduleId IS NOT NULL;
COMMIT TRANSACTION;
GO
SET NOEXEC OFF;
