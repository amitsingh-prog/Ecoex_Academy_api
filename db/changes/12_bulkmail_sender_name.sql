/* 12 of 12 - Sender name for BulkMails
   New column: tb_Webinars.SenderName
   Safe to run again. Run the files in number order. No existing row is changed.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 12_bulkmail_sender_name.sql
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
-- The name each BulkMail is sent from. Mails saved before have none and go out as "Ecoex Academy".
IF OBJECT_ID('dbo.tb_Webinars') IS NULL
    THROW 50001, 'tb_Webinars is missing. Run 07_webinar.sql first.', 1;

IF COL_LENGTH('dbo.tb_Webinars', 'SenderName') IS NULL
    ALTER TABLE dbo.tb_Webinars ADD SenderName nvarchar(100) NULL;
GO
SET NOEXEC OFF;
