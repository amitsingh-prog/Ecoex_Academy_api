-- Admin bulk features: three new tables. No existing table or column is changed.
-- Run once on the Academy database before starting the new API.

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
CREATE UNIQUE INDEX UX_EmailDispatches_Zoom ON dbo.tb_EmailDispatches(SessionId, UserId) WHERE MailType = 'Zoom';
CREATE UNIQUE INDEX UX_EmailDispatches_Reminder ON dbo.tb_EmailDispatches(ScheduleId, UserId) WHERE ScheduleId IS NOT NULL;
