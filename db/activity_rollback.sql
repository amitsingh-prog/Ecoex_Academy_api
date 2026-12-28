/*
  Removes the activity log. THE RECORDED HISTORY IS DELETED with it: export it first
  (Activity Log > Export Excel) or back up the table. Stop the API before running.
  No other table is touched.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_ActivityLog') IS NOT NULL
    DROP TABLE dbo.tb_ActivityLog;   -- its trigger and indexes go with it

COMMIT TRANSACTION;
