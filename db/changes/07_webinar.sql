/* 7 of 9 - Webinar menu
   New tables: tb_Webinars, tb_WebinarRecipients
   Safe to run again. Run the files in number order.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 07_webinar.sql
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
SET NOEXEC OFF;
