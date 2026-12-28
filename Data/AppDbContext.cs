using Ecoeex_Academy_Api.Model;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Ecoeex_Academy_Api.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options)
            : base(options)
        {
        }

        public DbSet<Course> tb_Courses { get; set; }
        public DbSet<CourseDetail> tb_CourseDetails { get; set; }
        public DbSet<Ecoex_Academy_Api.Model.RecycleBinItem> tb_RecycleBin { get; set; }
        public DbSet<PricingSetting> tb_PricingSettings { get; set; }
        public DbSet<User> tb_Users { get; set; }
        public DbSet<RegistrationGroup> tb_RegistrationGroups { get; set; }
        public DbSet<RegistrationGroupMember> tb_RegistrationGroupMembers { get; set; }
        public DbSet<OtpRequest> tb_OtpRequests { get; set; }
        public DbSet<Order> tb_Orders { get; set; }
        public DbSet<OrderCourse> tb_OrderCourses { get; set; }
        public DbSet<Payment> tb_Payments { get; set; }
        public DbSet<Enrollment> tb_Enrollments { get; set; }
        public DbSet<ZoomAccess> tb_ZoomAccess { get; set; }

        public DbSet<RecordingAccess> tb_RecordingAccess { get; set; }
        public DbSet<AdminUser> tb_AdminUsers { get; set; }
        public DbSet<tb_social_media_count> tb_social_media_count { get; set; }

        // Roles and permissions (db/rbac.sql)
        public DbSet<Role> tb_Roles { get; set; }
        public DbSet<RolePermission> tb_RolePermissions { get; set; }
        public DbSet<UserPermission> tb_UserPermissions { get; set; }

        // Activity log (db/activity.sql)
        public DbSet<ActivityLog> tb_ActivityLog { get; set; }
        public DbSet<SessionParticipant> tb_SessionParticipant { get; set; }
        public DbSet<Certificate> tb_Certificate { get; set; }
        public DbSet<tb_joining_reminder> tb_joining_reminder { get; set; }

        // Existing table
        public DbSet<tb_userdetail> tb_userdetail { get; set; }

        // Admin bulk features (db/admin_bulk.sql)
        public DbSet<CourseSession> tb_CourseSessions { get; set; }
        public DbSet<ReminderSchedule> tb_ReminderSchedules { get; set; }
        public DbSet<EmailDispatch> tb_EmailDispatches { get; set; }
        public DbSet<Ecoex_Academy_Api.Model.Webinar> tb_Webinars { get; set; }
        public DbSet<Ecoex_Academy_Api.Model.WebinarRecipient> tb_WebinarRecipients { get; set; }

        // Email footer and unsubscribe list (db/email_footer.sql)
        public DbSet<Ecoex_Academy_Api.Model.EmailFooter> tb_EmailFooter { get; set; }
        public DbSet<Ecoex_Academy_Api.Model.EmailUnsubscribe> tb_EmailUnsubscribes { get; set; }
        public DbSet<UserInterestedCourse> UserInterestedCourses { get; set; }

        // Knowledge module (db/knowledge.sql)
        public DbSet<KnowledgeSettings> knowledge_settings { get; set; }
        public DbSet<KnowledgeMaster> knowledge_master { get; set; }
        public DbSet<KnowledgeDetail> knowledge_master_details { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Ecoex_Academy_Api.Model.EmailFooter>().ToTable("tb_EmailFooter")
                .Property(x => x.Id).ValueGeneratedNever();
            modelBuilder.Entity<Ecoex_Academy_Api.Model.EmailUnsubscribe>().ToTable("tb_EmailUnsubscribes");
            modelBuilder.Entity<Ecoex_Academy_Api.Model.Webinar>().ToTable("tb_Webinars")
                .HasMany(x => x.Recipients).WithOne().HasForeignKey(x => x.WebinarId)
                .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<Ecoex_Academy_Api.Model.WebinarRecipient>().ToTable("tb_WebinarRecipients");

            // -----------------------------
            // Table Mapping
            // -----------------------------
            modelBuilder.Entity<Course>().ToTable("tb_Courses");
            modelBuilder.Entity<User>().ToTable("tb_Users");
            modelBuilder.Entity<PricingSetting>().ToTable("tb_PricingSettings");
            modelBuilder.Entity<RegistrationGroup>().ToTable("tb_RegistrationGroups");
            modelBuilder.Entity<RegistrationGroupMember>().ToTable("tb_RegistrationGroupMembers");
            modelBuilder.Entity<OtpRequest>().ToTable("tb_OtpRequests");
            modelBuilder.Entity<Order>().ToTable("tb_Orders");
            modelBuilder.Entity<OrderCourse>().ToTable("tb_OrderCourses");
            modelBuilder.Entity<Payment>().ToTable("tb_Payments");
            modelBuilder.Entity<Enrollment>().ToTable("tb_Enrollments");
            modelBuilder.Entity<ZoomAccess>().ToTable("tb_ZoomAccess");

            modelBuilder.Entity<RecordingAccess>().ToTable("tb_RecordingAccess");
            modelBuilder.Entity<AdminUser>().ToTable("tb_AdminUsers");
            modelBuilder.Entity<Role>().ToTable("tb_Roles").HasKey(x => x.RoleId);
            modelBuilder.Entity<ActivityLog>().ToTable("tb_ActivityLog", t => t.HasTrigger("trg_ActivityLog_ReadOnly"))
                .HasKey(x => x.ActivityId);
            modelBuilder.Entity<RolePermission>().ToTable("tb_RolePermissions").HasKey(x => new { x.RoleId, x.Module, x.Action });
            modelBuilder.Entity<UserPermission>().ToTable("tb_UserPermissions").HasKey(x => new { x.AdminUserId, x.Module, x.Action });
            modelBuilder.Entity<tb_social_media_count>().ToTable("tb_social_media_count");
            modelBuilder.Entity<Certificate>().ToTable("tb_Certificates");
            modelBuilder.Entity<SessionParticipant>().ToTable("tb_SessionParticipants");
            modelBuilder.Entity<tb_joining_reminder>().ToTable("tb_joining_reminder");

            // -----------------------------
            // Composite Keys
            // -----------------------------
            modelBuilder.Entity<OrderCourse>()
                .HasKey(x => new { x.OrderId, x.CourseID });



            // -----------------------------
            // Relationships
            // -----------------------------


            modelBuilder.Entity<RegistrationGroupMember>()
             .HasOne(x => x.PrimaryUser)
             .WithMany()
             .HasForeignKey(x => x.PrimaryUserId)
             .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<RegistrationGroupMember>()
                .HasOne(x => x.MemberUser)
                .WithMany()
                .HasForeignKey(x => x.MemberUserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<RegistrationGroupMember>()
                .HasOne(x => x.Group)
                .WithMany(x => x.Members)
                .HasForeignKey(x => x.GroupId);

            modelBuilder.Entity<Order>()
                .HasOne(x => x.PayerUser)
                .WithMany(x => x.Orders)
                .HasForeignKey(x => x.PayerUserId);

            modelBuilder.Entity<OrderCourse>()
                .HasOne(x => x.Order)
                .WithMany(x => x.OrderCourses)
                .HasForeignKey(x => x.OrderId);

            modelBuilder.Entity<OrderCourse>()
                .HasOne(x => x.Course)
                .WithMany(x => x.OrderCourses)
                .HasForeignKey(x => x.CourseID);

            modelBuilder.Entity<Payment>()
                .HasOne(x => x.Order)
                .WithOne(x => x.Payment)
                .HasForeignKey<Payment>(x => x.OrderId);

            modelBuilder.Entity<Enrollment>()
                .HasOne(x => x.Order)
                .WithMany(x => x.Enrollments)
                .HasForeignKey(x => x.OrderId);

            modelBuilder.Entity<Enrollment>()
                .HasOne(x => x.User)
                .WithMany(x => x.Enrollments)
                .HasForeignKey(x => x.UserId);

            modelBuilder.Entity<Enrollment>()
                .HasOne(x => x.Course)
                .WithMany(x => x.Enrollments)
                .HasForeignKey(x => x.CourseID);

            modelBuilder.Entity<ZoomAccess>()
                .HasOne(x => x.Enrollment)
                .WithMany(x => x.ZoomAccesses)
                .HasForeignKey(x => x.EnrollmentId);

            modelBuilder.Entity<ZoomAccess>()
                .HasOne(x => x.User)
                .WithMany(x => x.ZoomAccesses)
                .HasForeignKey(x => x.UserId);



            modelBuilder.Entity<RecordingAccess>()
                .HasOne(x => x.Enrollment)
                .WithMany(x => x.RecordingAccesses)
                .HasForeignKey(x => x.EnrollmentId);

            modelBuilder.Entity<RecordingAccess>()
                .HasOne(x => x.User)
                .WithMany(x => x.RecordingAccesses)
                .HasForeignKey(x => x.UserId);

            modelBuilder.Entity<RecordingAccess>()
                .HasOne(x => x.Course)
                .WithMany(x => x.RecordingAccesses)
                .HasForeignKey(x => x.CourseID);

            modelBuilder.Entity<Certificate>()
    .Property(x => x.CertificateEmailStatus)
    .HasConversion<string>();




            modelBuilder.Entity<SessionParticipant>()
                  .Property(x => x.ZoomEmailStatus)
                  .HasConversion<string>();

            modelBuilder.Entity<SessionParticipant>()
                .Property(x => x.ReminderEmailStatus)
                .HasConversion<string>();

            modelBuilder.Entity<tb_joining_reminder>()
     .Property(x => x.ReminderEmailStatus)
     .HasConversion<string>();

            // Course page text, one row per course
            modelBuilder.Entity<CourseDetail>().ToTable("tb_CourseDetails")
                .HasOne<Course>().WithMany().HasForeignKey(x => x.CourseID)
                .OnDelete(DeleteBehavior.Cascade);

            // Admin bulk features
            modelBuilder.Entity<CourseSession>().ToTable("tb_CourseSessions")
                .HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseID)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ReminderSchedule>().ToTable("tb_ReminderSchedules")
                .HasOne(x => x.Session).WithMany().HasForeignKey(x => x.SessionId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<EmailDispatch>().ToTable("tb_EmailDispatches")
                .HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<EmailDispatch>()
                .HasIndex(x => new { x.SessionId, x.UserId }, "UX_EmailDispatches_Zoom")
                .IsUnique().HasFilter("[MailType] = 'Zoom'");
            modelBuilder.Entity<EmailDispatch>()
                .HasIndex(x => new { x.ScheduleId, x.UserId }, "UX_EmailDispatches_Reminder")
                .IsUnique().HasFilter("[ScheduleId] IS NOT NULL");            modelBuilder.Entity<Course>()
                .Property(x => x.Intrested)
                .HasColumnName("intrested");

            modelBuilder.Entity<UserInterestedCourse>()
                .ToTable("user_intrested_courses");

            modelBuilder.Entity<UserInterestedCourse>()
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<UserInterestedCourse>()
                .HasOne(x => x.Course)
                .WithMany()
                .HasForeignKey(x => x.CourseID)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<UserInterestedCourse>()
                .HasIndex(x => new { x.UserId, x.CourseID })
                .HasDatabaseName("UQ_user_intrested_courses")
                .IsUnique();
        }
    }
}