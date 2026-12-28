/* ALL database changes in one file: files 01 to 12 in order.

   NEW TABLES
     knowledge_settings, knowledge_master, knowledge_master_details    Knowledge pages
     tb_CourseSessions, tb_ReminderSchedules, tb_EmailDispatches       sessions, reminders, mail status
     tb_Roles, tb_RolePermissions, tb_UserPermissions                  roles and permissions
     tb_ActivityLog                                                    activity log (read-only)
     tb_CourseDetails                                                  course page text
     tb_Webinars, tb_WebinarRecipients                                 BulkMails
     tb_EmailFooter, tb_EmailUnsubscribes                              email footer and unsubscribe
     user_intrested_courses                                            interested courses
     tb_RecycleBin                                                     Recycle Bin

   NEW COLUMNS
     tb_AdminUsers.RoleId, tb_AdminUsers.IsActive
     tb_Courses.OldPrice, tb_Courses.intrested
     tb_Webinars.BodyBlocks, tb_Webinars.SenderName
     tb_CourseDetails.DraftJson

   Safe to run again: whatever is already there is skipped. No existing row is deleted.
   Back up the database first, and stop the API while it runs.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i all_changes.sql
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
IF NOT EXISTS (SELECT 1 FROM dbo.tb_AdminUsers WHERE Email = N'info@ecoex.market')
BEGIN
    RAISERROR('info@ecoex.market is not in tb_AdminUsers. Create that admin first. Nothing was changed.', 16, 1);
    SET NOEXEC ON;
END
GO
/* ============================================================
   1. 01_knowledge.sql - Knowledge pages
   ============================================================ */
PRINT N'--- 01_knowledge.sql';
/* Knowledge module tables (SQL Server).
   Safe to run again: each table is created only if it does not exist.
   It does not change any existing table. */

IF OBJECT_ID('dbo.knowledge_settings', 'U') IS NULL
CREATE TABLE dbo.knowledge_settings (
    id                 INT            NOT NULL CONSTRAINT PK_knowledge_settings PRIMARY KEY
                                      CONSTRAINT CK_knowledge_settings_one_row CHECK (id = 1),
    logo_url           NVARCHAR(500)  NULL,
    header_title       NVARCHAR(200)  NULL,
    header_description NVARCHAR(1000) NULL,
    header_image_url   NVARCHAR(500)  NULL,
    updated_at         DATETIME2      NULL
);
GO

IF OBJECT_ID('dbo.knowledge_master', 'U') IS NULL
CREATE TABLE dbo.knowledge_master (
    id                INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_knowledge_master PRIMARY KEY,
    title             NVARCHAR(200) NOT NULL,
    slug              NVARCHAR(220) NOT NULL,
    short_description NVARCHAR(500) NULL,
    image_url         NVARCHAR(500) NULL,
    sort_order        INT           NOT NULL CONSTRAINT DF_knowledge_master_sort DEFAULT 0,
    status            VARCHAR(10)   NOT NULL CONSTRAINT DF_knowledge_master_status DEFAULT 'inactive'
                                    CONSTRAINT CK_knowledge_master_status CHECK (status IN ('active','inactive')),
    is_deleted        BIT           NOT NULL CONSTRAINT DF_knowledge_master_deleted DEFAULT 0,
    created_at        DATETIME2     NOT NULL CONSTRAINT DF_knowledge_master_created DEFAULT SYSDATETIME(),
    updated_at        DATETIME2     NULL,
    created_by        INT           NULL,
    page_json         NVARCHAR(MAX) NULL   -- page header and footer of the detail page
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_knowledge_master_slug'
               AND object_id = OBJECT_ID('dbo.knowledge_master'))
    CREATE UNIQUE INDEX UX_knowledge_master_slug ON dbo.knowledge_master (slug) WHERE is_deleted = 0;
GO

IF OBJECT_ID('dbo.knowledge_master_details', 'U') IS NULL
CREATE TABLE dbo.knowledge_master_details (
    id                  INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_knowledge_master_details PRIMARY KEY,
    knowledge_master_id INT           NOT NULL CONSTRAINT FK_knowledge_details_master
                                      REFERENCES dbo.knowledge_master (id),
    section_title       NVARCHAR(200) NOT NULL,
    menu_name           NVARCHAR(60)  NOT NULL,
    card_text           NVARCHAR(200) NULL,
    label               NVARCHAR(200) NULL,
    description         NVARCHAR(MAX) NULL,  -- rich text
    image_url           NVARCHAR(500) NULL,
    blocks_json         NVARCHAR(MAX) NULL,  -- content blocks
    sort_order          INT           NOT NULL CONSTRAINT DF_knowledge_details_sort DEFAULT 0,
    status              VARCHAR(10)   NOT NULL CONSTRAINT DF_knowledge_details_status DEFAULT 'inactive'
                                      CONSTRAINT CK_knowledge_details_status CHECK (status IN ('active','inactive')),
    is_deleted          BIT           NOT NULL CONSTRAINT DF_knowledge_details_deleted DEFAULT 0,
    created_at          DATETIME2     NOT NULL CONSTRAINT DF_knowledge_details_created DEFAULT SYSDATETIME(),
    updated_at          DATETIME2     NULL
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_knowledge_details_master'
               AND object_id = OBJECT_ID('dbo.knowledge_master_details'))
    CREATE INDEX IX_knowledge_details_master ON dbo.knowledge_master_details (knowledge_master_id, sort_order);
GO
/* ============================================================
   2. 02_admin_bulk.sql - Sessions, reminders and mail status
   ============================================================ */
PRINT N'--- 02_admin_bulk.sql';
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
/* ============================================================
   3. 03_rbac.sql - Roles and permissions
   ============================================================ */
PRINT N'--- 03_rbac.sql';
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
/* ============================================================
   4. 04_activity.sql - Activity log
   ============================================================ */
PRINT N'--- 04_activity.sql';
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
/* ============================================================
   5. 05_course_details.sql - Course page details
   ============================================================ */
PRINT N'--- 05_course_details.sql';
/*
  Course page details. Run once on the database, before starting the new API.
  Safe to run again. It adds one table; no existing table or row is changed.

    tb_CourseDetails   the text of a course's detail page, one row per course

  tb_Courses has no place for highlights, audience, tags and so on, so they get their own table.
  The rows below are the text the page showed for courses 1, 2 and 4, so those pages look the same.
  A row that already exists is never overwritten.

  This file has Indian rupee signs and emoji: run it with  sqlcmd -f 65001 -I -b -i 05_course_details.sql
  (or open it in SSMS).
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_CourseDetails') IS NULL
BEGIN
    CREATE TABLE dbo.tb_CourseDetails (
        CourseDetailId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CourseDetails PRIMARY KEY,
        CourseID       int NOT NULL
            CONSTRAINT FK_CourseDetails_Courses FOREIGN KEY REFERENCES dbo.tb_Courses (CourseID) ON DELETE CASCADE,
        [Level]        nvarchar(50)   NULL,
        [Duration]     nvarchar(50)   NULL,
        [Language]     nvarchar(50)   NULL,
        [Format]       nvarchar(50)   NULL,
        [Certificate]  nvarchar(50)   NULL,
        OverviewTitle  nvarchar(200)  NULL,
        Overview       nvarchar(4000) NULL,   -- one line is a paragraph, several lines are a list
        OfferTitle     nvarchar(200)  NULL,
        OfferText      nvarchar(1000) NULL,
        Highlights     nvarchar(4000) NULL,   -- one per line
        AudienceTitle  nvarchar(200)  NULL,
        Audience       nvarchar(4000) NULL,   -- one per line
        Tags           nvarchar(500)  NULL,   -- separated by commas
        CtaTitle       nvarchar(200)  NULL,
        CtaText        nvarchar(500)  NULL,
        UpdatedAt      datetime2      NOT NULL CONSTRAINT DF_CourseDetails_Updated DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_CourseDetails_Course UNIQUE (CourseID)
    );
END;

IF EXISTS (SELECT 1 FROM dbo.tb_Courses WHERE CourseID = 1)
   AND NOT EXISTS (SELECT 1 FROM dbo.tb_CourseDetails WHERE CourseID = 1)
    INSERT INTO dbo.tb_CourseDetails (CourseID, [Level], [Duration], [Language], [Format], [Certificate], [OverviewTitle], [Overview], [OfferTitle], [OfferText], [Highlights], [AudienceTitle], [Audience], [Tags], [CtaTitle], [CtaText])
    VALUES (1,
        N'Beginner',
        N'4 Hours',
        N'English',
        N'Live Session',
        N'Yes',
        N'For Infrastructure Development Businesses',
        N'A comprehensive understanding of India’s new Solid Waste Management Rules, 2026 and the circular economy opportunities they unlock across collection, processing, material recovery, and waste-to-energy. Participants will explore regulatory compliance, emerging business models, financing mechanisms, technology solutions, and the role of ESG & BRSR in enabling sustainable waste enterprises and access to green finance.',
        N'Get ₹900 in Course Credits!',
        N'Register for our course and receive ₹900 in credits, redeemable towards your next course module.',
        REPLACE(N'SWM Rules, 2026
Circular Economy Business
Emerging Waste Businesses
EPR, ESG & BRSR
Clean Tech Solutions', NCHAR(13), N''),
        N'Industry & Sustainability Professionals.',
        REPLACE(N'🏗️ Students and graduates aspiring to build careers in sustainability.
🏦 Working professionals exploring ESG and climate-related roles.
📊 ESG, sustainability & risk officers
🏛️ Individuals interested in climate action and the green economy.', NCHAR(13), N''),
        N'ESG, Sustainability, Free Course, Beginner, Environment, CSR',
        N'Ready to lead ESG ?',
        N'Join the next live cohort and earn your Certificate of Participation from EcoEx Academy.');

IF EXISTS (SELECT 1 FROM dbo.tb_Courses WHERE CourseID = 2)
   AND NOT EXISTS (SELECT 1 FROM dbo.tb_CourseDetails WHERE CourseID = 2)
    INSERT INTO dbo.tb_CourseDetails (CourseID, [Level], [Duration], [Language], [Format], [Certificate], [OverviewTitle], [Overview], [OfferTitle], [OfferText], [Highlights], [AudienceTitle], [Audience], [Tags], [CtaTitle], [CtaText])
    VALUES (2,
        N'Beginner',
        N'4 Hours',
        N'English',
        N'Live Session',
        N'Yes',
        N'For Infrastructure Development Businesses',
        N'This programme equips stakeholders in infrastructure sector with a practical understanding of Environmental, Social, and Governance (ESG) frameworks and India’s Business Responsibility and Sustainability Reporting (BRSR) requirements mandated by SEBI for rural and urban infrastructure. Participants will explore ESG materiality across the project lifecycle, from planning and design to construction, operations, and decommissioning and develop insights into ESG disclosures, risk management, finance, and alignment with national and international sustainability commitments.',
        N'Get ₹900 in Course Credits!',
        N'Register for our course and receive ₹900 in credits, redeemable towards your next course module.',
        REPLACE(N'ESG & Infrastructure Lifecycle
BRSR & ESG Reporting
Environmental Management
Green Finance & Due Diligence
ESG as a Strategic Advantage', NCHAR(13), N''),
        N'Industry & Sustainability Professionals.',
        REPLACE(N'🏗️ Students and graduates aspiring to build careers in sustainability.
🏦 Working professionals exploring ESG and climate-related roles.
📊 ESG, sustainability & risk officers
🏛️ Individuals interested in climate action and the green economy.', NCHAR(13), N''),
        N'ESG, Sustainability, Free Course, Beginner, Environment, CSR',
        N'Ready to lead ESG ?',
        N'Join the next live cohort and earn your Certificate of Participation from EcoEx Academy.');

IF EXISTS (SELECT 1 FROM dbo.tb_Courses WHERE CourseID = 4)
   AND NOT EXISTS (SELECT 1 FROM dbo.tb_CourseDetails WHERE CourseID = 4)
    INSERT INTO dbo.tb_CourseDetails (CourseID, [Level], [Duration], [Language], [Format], [Certificate], [OverviewTitle], [Overview], [OfferTitle], [OfferText], [Highlights], [AudienceTitle], [Audience], [Tags], [CtaTitle], [CtaText])
    VALUES (4,
        N'Beginner',
        N'4 Hours',
        N'English',
        N'Live Session',
        N'Yes',
        NULL,
        REPLACE(N'Understand the basics of climate science and sustainability.
Learn ESG principles and the global Net Zero transition.
Explore greenhouse gas emissions and their impact.
Understand international climate frameworks.
Learn about India’s climate commitments.
Explore corporate sustainability and materiality assessment.
Understand the impact of climate and ESG on businesses and industries.', NCHAR(13), N''),
        N'Get ₹900 in Course Credits!',
        N'Register for our course and receive ₹900 in credits, redeemable towards your next course module.',
        REPLACE(N'Introduction to Climate Science
Greenhouse Gases & Their Environmental Impact
Climate Change Impacts & Global Assessments
International Climate Agreements & Frameworks
India''s Climate Commitments & Policy Landscape', NCHAR(13), N''),
        N'Industry & Sustainability Professionals.',
        REPLACE(N'🏗️ Students and graduates aspiring to build careers in sustainability.
🏦 Working professionals exploring ESG and climate-related roles.
📊 ESG, sustainability & risk officers
🏛️ Individuals interested in climate action and the green economy.', NCHAR(13), N''),
        N'ESG, Sustainability, Free Course, Beginner, Environment, CSR',
        N'Ready to lead ESG ?',
        N'Join the next live cohort and earn your Certificate of Participation from EcoEx Academy.');

COMMIT TRANSACTION;
GO
/* ============================================================
   6. 06_course_old_price.sql - Old price of a course
   ============================================================ */
PRINT N'--- 06_course_old_price.sql';
/*
  Adds the optional old price of a course: tb_Courses.OldPrice.
  The user site shows it crossed out next to the price. Nothing is charged from it.
  Run it before starting the new API. Safe to run twice. Undo with rollback\06_course_old_price_rollback.sql.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i 06_course_old_price.sql
*/
SET NOCOUNT ON;

IF COL_LENGTH('dbo.tb_Courses', 'OldPrice') IS NULL
    ALTER TABLE dbo.tb_Courses ADD OldPrice decimal(10, 2) NULL;

PRINT 'Done: tb_Courses has the OldPrice column.';
GO
/* ============================================================
   7. 07_webinar.sql - Webinar menu
   ============================================================ */
PRINT N'--- 07_webinar.sql';
/*
  The Webinar menu: tb_Webinars (the mail and the meeting) and tb_WebinarRecipients (each address and
  whether it was sent). Both are new tables; no existing table is changed.
  Run it before starting the new API. Safe to run twice. Undo with rollback\07_webinar_rollback.sql.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i 07_webinar.sql
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_Webinars') IS NULL
    CREATE TABLE dbo.tb_Webinars
    (
        WebinarId    int IDENTITY(1,1) NOT NULL CONSTRAINT PK_tb_Webinars PRIMARY KEY,
        Subject      nvarchar(200)  NOT NULL,
        BodyFileName nvarchar(200)  NOT NULL,
        BodyHtml     nvarchar(max)  NOT NULL,
        ZoomLink     nvarchar(1000) NOT NULL,
        MeetingId    nvarchar(50)   NOT NULL,
        Passcode     nvarchar(50)   NOT NULL,
        WebinarDate  datetime2      NOT NULL,
        Status       nvarchar(20)   NOT NULL CONSTRAINT DF_tb_Webinars_Status DEFAULT 'Not sent',
        SentAt       datetime2      NULL,
        Response     nvarchar(1000) NULL,
        CreatedBy    nvarchar(256)  NOT NULL,
        CreatedAt    datetime2      NOT NULL,
        UpdatedAt    datetime2      NULL
    );

IF OBJECT_ID('dbo.tb_WebinarRecipients') IS NULL
    CREATE TABLE dbo.tb_WebinarRecipients
    (
        RecipientId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_tb_WebinarRecipients PRIMARY KEY,
        WebinarId   int           NOT NULL CONSTRAINT FK_tb_WebinarRecipients_Webinar
                                  REFERENCES dbo.tb_Webinars (WebinarId) ON DELETE CASCADE,
        Email       nvarchar(256) NOT NULL,
        Kind        nvarchar(3)   NOT NULL CONSTRAINT CK_tb_WebinarRecipients_Kind CHECK (Kind IN ('to', 'cc', 'bcc')),
        Status      nvarchar(20)  NOT NULL CONSTRAINT DF_tb_WebinarRecipients_Status DEFAULT 'Not sent',
        SentAt      datetime2     NULL,
        CONSTRAINT UX_tb_WebinarRecipients_Email UNIQUE (WebinarId, Email)
    );

COMMIT;
PRINT 'Done: tb_Webinars and tb_WebinarRecipients are ready.';
GO
/* ============================================================
   8. 08_email_footer.sql - Email footer and unsubscribe
   ============================================================ */
PRINT N'--- 08_email_footer.sql';
/*
  The email footer, unsubscribe list and email blocks.
    tb_EmailFooter       new table: the footer settings (one row)
    tb_EmailUnsubscribes new table: addresses that asked for no more webinar mails
    tb_Webinars          new column BodyBlocks: the images and buttons of a mail, so it can be edited again
  Nothing existing is changed or removed. Run 07_webinar.sql first. Safe to run twice.
  Run it before starting the new API. Undo with rollback\08_email_footer_rollback.sql.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i 08_email_footer.sql
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_EmailFooter') IS NULL
    CREATE TABLE dbo.tb_EmailFooter
    (
        Id           int            NOT NULL CONSTRAINT PK_tb_EmailFooter PRIMARY KEY
                                    CONSTRAINT CK_tb_EmailFooter_OneRow CHECK (Id = 1),
        ImagePath    nvarchar(300)  NULL,
        ImageWidth   int            NOT NULL CONSTRAINT DF_tb_EmailFooter_Width DEFAULT 160,
        FacebookUrl  nvarchar(500)  NULL,
        InstagramUrl nvarchar(500)  NULL,
        LinkedInUrl  nvarchar(500)  NULL,
        YouTubeUrl   nvarchar(500)  NULL,
        CompanyName  nvarchar(200)  NOT NULL,
        Address      nvarchar(300)  NOT NULL,
        AddressLink  nvarchar(500)  NULL,
        Note         nvarchar(500)  NULL,
        BaseUrl      nvarchar(300)  NULL,
        UpdatedBy    nvarchar(190)  NOT NULL,
        UpdatedAt    datetime2      NOT NULL
    );

IF OBJECT_ID('dbo.tb_EmailUnsubscribes') IS NULL
    CREATE TABLE dbo.tb_EmailUnsubscribes
    (
        Email          nvarchar(256) NOT NULL CONSTRAINT PK_tb_EmailUnsubscribes PRIMARY KEY,
        UnsubscribedAt datetime2     NOT NULL,
        IpAddress      nvarchar(64)  NULL
    );

IF OBJECT_ID('dbo.tb_Webinars') IS NULL
    THROW 50000, 'Run 07_webinar.sql first.', 1;

IF COL_LENGTH('dbo.tb_Webinars', 'BodyBlocks') IS NULL
    ALTER TABLE dbo.tb_Webinars ADD BodyBlocks nvarchar(max) NULL;

COMMIT;
PRINT 'Done: the email footer tables and tb_Webinars.BodyBlocks are ready.';
GO
/* ============================================================
   9. 09_interested_courses.sql - Interested courses
   ============================================================ */
PRINT N'--- 09_interested_courses.sql';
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
/* ============================================================
   10. 10_course_details_draft.sql - Save and Final Save
   ============================================================ */
PRINT N'--- 10_course_details_draft.sql';
-- "Save" keeps the course page text here; "Final Save" moves it into the columns the user site reads.
IF OBJECT_ID('dbo.tb_CourseDetails') IS NULL
    THROW 50001, 'tb_CourseDetails is missing. Run 05_course_details.sql first.', 1;

IF COL_LENGTH('dbo.tb_CourseDetails', 'DraftJson') IS NULL
    ALTER TABLE dbo.tb_CourseDetails ADD DraftJson nvarchar(max) NULL;
GO
/* ============================================================
   11. 11_recycle_bin.sql - Recycle Bin
   ============================================================ */
PRINT N'--- 11_recycle_bin.sql';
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
/* ============================================================
   12. 12_bulkmail_sender_name.sql - Sender name for BulkMails
   ============================================================ */
PRINT N'--- 12_bulkmail_sender_name.sql';
-- The name each BulkMail is sent from. Mails saved before have none and go out as "Ecoex Academy".
IF OBJECT_ID('dbo.tb_Webinars') IS NULL
    THROW 50001, 'tb_Webinars is missing. Run 07_webinar.sql first.', 1;

IF COL_LENGTH('dbo.tb_Webinars', 'SenderName') IS NULL
    ALTER TABLE dbo.tb_Webinars ADD SenderName nvarchar(100) NULL;

GO
/* ============================================================
   Result: every new table and column should say OK
   ============================================================ */
SELECT x.Item, CASE WHEN x.Found IS NULL THEN 'MISSING' ELSE 'OK' END AS Result
FROM (VALUES
    ('table tb_Roles',                 OBJECT_ID('dbo.tb_Roles')),
    ('table tb_RolePermissions',       OBJECT_ID('dbo.tb_RolePermissions')),
    ('table tb_UserPermissions',       OBJECT_ID('dbo.tb_UserPermissions')),
    ('table tb_ActivityLog',           OBJECT_ID('dbo.tb_ActivityLog')),
    ('table tb_CourseSessions',        OBJECT_ID('dbo.tb_CourseSessions')),
    ('table tb_ReminderSchedules',     OBJECT_ID('dbo.tb_ReminderSchedules')),
    ('table tb_EmailDispatches',       OBJECT_ID('dbo.tb_EmailDispatches')),
    ('table tb_Webinars',              OBJECT_ID('dbo.tb_Webinars')),
    ('table tb_WebinarRecipients',     OBJECT_ID('dbo.tb_WebinarRecipients')),
    ('table tb_EmailFooter',           OBJECT_ID('dbo.tb_EmailFooter')),
    ('table tb_EmailUnsubscribes',     OBJECT_ID('dbo.tb_EmailUnsubscribes')),
    ('table tb_CourseDetails',         OBJECT_ID('dbo.tb_CourseDetails')),
    ('table tb_RecycleBin',            OBJECT_ID('dbo.tb_RecycleBin')),
    ('table user_intrested_courses',   OBJECT_ID('dbo.user_intrested_courses')),
    ('table knowledge_settings',       OBJECT_ID('dbo.knowledge_settings')),
    ('table knowledge_master',         OBJECT_ID('dbo.knowledge_master')),
    ('table knowledge_master_details', OBJECT_ID('dbo.knowledge_master_details')),
    ('column tb_AdminUsers.RoleId',    COL_LENGTH('dbo.tb_AdminUsers', 'RoleId')),
    ('column tb_AdminUsers.IsActive',  COL_LENGTH('dbo.tb_AdminUsers', 'IsActive')),
    ('column tb_Courses.OldPrice',     COL_LENGTH('dbo.tb_Courses', 'OldPrice')),
    ('column tb_Courses.intrested',    COL_LENGTH('dbo.tb_Courses', 'intrested')),
    ('column tb_Webinars.BodyBlocks',  COL_LENGTH('dbo.tb_Webinars', 'BodyBlocks')),
    ('column tb_CourseDetails.DraftJson', COL_LENGTH('dbo.tb_CourseDetails', 'DraftJson')),
    ('column tb_Webinars.SenderName',  COL_LENGTH('dbo.tb_Webinars', 'SenderName'))
) AS x(Item, Found);
GO
GO
SET NOEXEC OFF;
