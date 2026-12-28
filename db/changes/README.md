# Database changes

Run on the Academy database. Back it up first and stop the API.

**Easiest:** run `all_changes.sql` only. It is files 01 to 12 together.

| File | What it changes |
|---|---|
| `01_knowledge.sql` | Knowledge pages. New tables: knowledge_settings, knowledge_master, knowledge_master_details |
| `02_admin_bulk.sql` | Sessions, reminders and mail status. New tables: tb_CourseSessions, tb_ReminderSchedules, tb_EmailDispatches |
| `03_rbac.sql` | Roles and permissions. New tables: tb_Roles, tb_RolePermissions, tb_UserPermissions. New columns: tb_AdminUsers.RoleId, tb_AdminUsers.IsActive. Data: adds the Super Admin and Admin roles and gives every admin one of them |
| `04_activity.sql` | Activity log. New table: tb_ActivityLog (with a trigger that makes it read-only) |
| `05_course_details.sql` | Course page details. New table: tb_CourseDetails. Data: adds the page text of courses 1, 2 and 4 where it is missing |
| `06_course_old_price.sql` | Old price of a course. New column: tb_Courses.OldPrice |
| `07_webinar.sql` | Webinar menu. New tables: tb_Webinars, tb_WebinarRecipients |
| `08_email_footer.sql` | Email footer and unsubscribe. New tables: tb_EmailFooter, tb_EmailUnsubscribes. New column: tb_Webinars.BodyBlocks |
| `09_interested_courses.sql` | Interested courses. New table: user_intrested_courses. New column: tb_Courses.intrested |
| `10_course_details_draft.sql` | Save and Final Save for course page details. New column: tb_CourseDetails.DraftJson |
| `11_recycle_bin.sql` | Recycle Bin. New table: tb_RecycleBin |
| `12_bulkmail_sender_name.sql` | Sender name for BulkMails. New column: tb_Webinars.SenderName |

`changes_for_10_points.sql` is files 10 and 11 together, for a database that already has 01 to 09.

Every file is safe to run twice.

`info@ecoex.market` must already be an admin account before file 03.

`optional_knowledge_content.sql` is not a structure change. It fills the "Double Materiality" Knowledge card, only if that card exists and is empty.

## Undo

The `rollback` folder has an undo file for 03 to 12. **They delete data.** Run them from 12 down to 03.
Files 01 and 02 came with the original project and have no undo file.

## Not included

Hangfire creates its own tables when the API starts, so they need no script.
