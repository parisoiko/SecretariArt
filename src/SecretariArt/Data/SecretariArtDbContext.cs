using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SecretariArt.Models;

namespace SecretariArt.Data;

public class SecretariArtDbContext(DbContextOptions<SecretariArtDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<MembershipEvent> MembershipEvents => Set<MembershipEvent>();
    public DbSet<OrganizationRules> OrganizationRules => Set<OrganizationRules>();
    public DbSet<Classroom> Classrooms => Set<Classroom>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseTeacher> CourseTeachers => Set<CourseTeacher>();
    public DbSet<CourseGroup> CourseGroups => Set<CourseGroup>();
    public DbSet<Bundle> Bundles => Set<Bundle>();
    public DbSet<BundleCourse> BundleCourses => Set<BundleCourse>();
    public DbSet<Enrolment> Enrolments => Set<Enrolment>();
    public DbSet<ClassSession> ClassSessions => Set<ClassSession>();
    public DbSet<TeacherAvailability> TeacherAvailability => Set<TeacherAvailability>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ScheduleDraft> ScheduleDrafts => Set<ScheduleDraft>();
    public DbSet<DraftSession> DraftSessions => Set<DraftSession>();
    public DbSet<DraftGap> DraftGaps => Set<DraftGap>();
    public DbSet<PaymentSettings> PaymentSettings => Set<PaymentSettings>();
    public DbSet<Discount> Discounts => Set<Discount>();
    public DbSet<StudentDiscount> StudentDiscounts => Set<StudentDiscount>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<Charge> Charges => Set<Charge>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<OutgoingEmail> OutgoingEmails => Set<OutgoingEmail>();
    public DbSet<EmailPreference> EmailPreferences => Set<EmailPreference>();
    public DbSet<CalendarFeed> CalendarFeeds => Set<CalendarFeed>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(user =>
        {
            user.Property(u => u.FirstName).HasMaxLength(100);
            user.Property(u => u.LastName).HasMaxLength(100);
            user.Property(u => u.Language).HasMaxLength(8);
            // Set once, on insert, or (the link stamp) only by ExecuteUpdate. Identity saves an account with
            // Context.Update, which writes every column from its copy: a copy loaded before a link was stamped (a wrong
            // password counted on Sign in at the same moment) would otherwise put the old time back, and the clean-up
            // could take an account whose link was just sent. Ignored after the insert, EF never writes them again.
            user.Property(u => u.CreatedAt).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
            user.Property(u => u.LastAccountLinkAt).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
        });

        builder.Entity<Organization>(organization =>
        {
            organization.Property(o => o.Name).HasMaxLength(150);
            organization.Property(o => o.City).HasMaxLength(100);
            organization.Property(o => o.ContactEmail).HasMaxLength(256);
            organization.Property(o => o.ContactPhone).HasMaxLength(30);
            organization.Property(o => o.OfficeEmail).HasMaxLength(Organization.OfficeEmailMaxLength);
            organization.Property(o => o.InviteCode).HasMaxLength(12);
            organization.Property(o => o.RejectionReason).HasMaxLength(RejectionReasons.MaxLength);

            // Enums as text: readable in the database and safe if values are reordered later.
            organization.Property(o => o.Type).HasConversion<string>().HasMaxLength(30);
            organization.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);

            organization.HasIndex(o => o.InviteCode).IsUnique();

            // Deleting a user must not silently delete the organisations they asked for.
            organization.HasOne(o => o.RequestedBy).WithMany()
                .HasForeignKey(o => o.RequestedById)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Membership>(membership =>
        {
            membership.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);
            membership.Property(m => m.Status).HasConversion<string>().HasMaxLength(20);
            membership.Property(m => m.RejectionReason).HasMaxLength(RejectionReasons.MaxLength);

            // One membership per person, organisation and role (a rejected request can be re-opened, not duplicated).
            membership.HasIndex(m => new { m.UserId, m.OrganizationId, m.Role }).IsUnique();
            // A school's admins (or teachers, or students) by status, without reading its other memberships: removing
            // an admin locks only the admin rows (MembershipService.LockAdminsAsync, B6 step 7). It also serves the
            // organisation's foreign key, so EF drops the single-column index.
            membership.HasIndex(m => new { m.OrganizationId, m.Role, m.Status });
            // What a membership event points at (membership history, step 3): the row and its school together, so an
            // event can't name another school than its membership's. Id alone is already unique; this costs one index.
            membership.HasAlternateKey(m => new { m.Id, m.OrganizationId });

            membership.HasOne(m => m.User).WithMany(u => u.Memberships)
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            membership.HasOne(m => m.Organization).WithMany(o => o.Memberships)
                .HasForeignKey(m => m.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);

            // Who removed the person (B6). Restrict: SQL Server refuses a second cascading path from users to
            // memberships, and accounts are never deleted.
            membership.HasOne(m => m.RemovedBy).WithMany()
                .HasForeignKey(m => m.RemovedById)
                .OnDelete(DeleteBehavior.Restrict);

            // Who decided it (B6 step 6). Restrict, for the same reason.
            membership.HasOne(m => m.DecidedBy).WithMany()
                .HasForeignKey(m => m.DecidedById)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Membership history (step 3): what happened to each membership, kept for good. The events go with their
        // membership row (cascade), which goes with its person or school. The person, school and who-did-it keys don't
        // cascade: SQL Server refuses a second cascading path from users (or organisations) to the events. They're NO
        // ACTION rather than Restrict (as DecidedById is): NO ACTION is checked once the statement's cascades are done,
        // so deleting a membership's person or school still takes its events through the membership (including the
        // person's own "asked" events, where they're also who did it), while an admin named on another person's
        // events can't be deleted. Accounts holding any are never cleaned up (UnconfirmedAccountCleanup.HoldsNothing).
        builder.Entity<MembershipEvent>(history =>
        {
            history.Property(e => e.Role).HasConversion<string>().HasMaxLength(20);
            history.Property(e => e.Kind).HasConversion<string>().HasMaxLength(40);
            history.Property(e => e.Reason).HasMaxLength(RejectionReasons.MaxLength);

            // A person's history at a school, and a school's Member changes, both newest first (paged by At + Id).
            history.HasIndex(e => new { e.OrganizationId, e.UserId, e.At });
            history.HasIndex(e => new { e.OrganizationId, e.At });

            // By membership and school together, so the database itself refuses an event whose school isn't its
            // membership's (Memberships' alternate key on Id + OrganizationId).
            history.HasOne(e => e.Membership).WithMany()
                .HasForeignKey(e => new { e.MembershipId, e.OrganizationId })
                .HasPrincipalKey(m => new { m.Id, m.OrganizationId })
                .OnDelete(DeleteBehavior.Cascade);
            history.HasOne(e => e.Organization).WithMany().HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.NoAction);
            history.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.NoAction);
            history.HasOne(e => e.By).WithMany().HasForeignKey(e => e.ById)
                .OnDelete(DeleteBehavior.NoAction);
        });

        ConfigureAdministration(builder);
        ConfigureScheduling(builder, Database.IsSqlServer());
        ConfigurePayments(builder);
        ConfigureGeneration(builder);
    }

    // Milestone 5. A draft belongs to its organisation and goes with it; its rows go with the draft. Group and room ids
    // are plain values: a draft that refers to something deleted since is refused when used (it's checked again).
    private static void ConfigureGeneration(ModelBuilder builder)
    {
        builder.Entity<ScheduleDraft>(draft =>
        {
            draft.Property(d => d.Mode).HasConversion<string>().HasMaxLength(20);
            draft.HasIndex(d => d.OrganizationId).IsUnique();
            draft.HasOne(d => d.Organization).WithMany().HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<DraftSession>(session =>
        {
            session.Property(s => s.Day).HasConversion<string>().HasMaxLength(10);
            session.Property(s => s.GroupLabel).HasMaxLength(250);
            session.HasOne(s => s.Draft).WithMany(d => d.Sessions).HasForeignKey(s => s.DraftId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<DraftGap>(gap =>
        {
            gap.Property(g => g.Reason).HasMaxLength(TextLimits.Long);
            gap.HasOne(g => g.Draft).WithMany(d => d.Gaps).HasForeignKey(g => g.DraftId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    // Milestone 4. Money is decimal(10,2). Charges and payments are never deleted with a student or course: the books
    // must still add up after someone leaves (Restrict, and the services don't delete them).
    private static void ConfigurePayments(ModelBuilder builder)
    {
        builder.Entity<Course>().Property(c => c.Pricing).HasConversion<string>().HasMaxLength(20);
        builder.Entity<Course>().Property(c => c.Price).HasPrecision(10, 2);
        builder.Entity<Bundle>().Property(b => b.MonthlyPrice).HasPrecision(10, 2);

        builder.Entity<PaymentSettings>(settings =>
        {
            settings.HasIndex(s => s.OrganizationId).IsUnique();
            settings.HasOne(s => s.Organization).WithOne().HasForeignKey<PaymentSettings>(s => s.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Discount>(discount =>
        {
            discount.Property(d => d.Name).HasMaxLength(100);
            discount.Property(d => d.Percent).HasPrecision(5, 2);
            discount.HasIndex(d => new { d.OrganizationId, d.Name }).IsUnique();
            discount.HasOne(d => d.Organization).WithMany().HasForeignKey(d => d.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<StudentDiscount>(discount =>
        {
            discount.Property(d => d.Percent).HasPrecision(5, 2);
            discount.Property(d => d.Reason).HasMaxLength(StudentDiscount.ReasonMaxLength);
            discount.HasIndex(d => new { d.OrganizationId, d.StudentId });
            discount.HasOne(d => d.Student).WithMany().HasForeignKey(d => d.StudentId).OnDelete(DeleteBehavior.Restrict);
            discount.HasOne(d => d.Discount).WithMany().HasForeignKey(d => d.DiscountId).OnDelete(DeleteBehavior.Restrict);
            discount.HasOne(d => d.Course).WithMany().HasForeignKey(d => d.CourseId).OnDelete(DeleteBehavior.Restrict);
            discount.HasOne(d => d.Bundle).WithMany().HasForeignKey(d => d.BundleId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Booking>(booking =>
        {
            booking.HasIndex(b => new { b.SessionId, b.Date, b.StudentId }).IsUnique();
            booking.HasIndex(b => new { b.OrganizationId, b.Date });
            // Taking a class off the timetable keeps its past check-ins (still billed) without their class; upcoming ones
            // are cancelled first, and their students told (BookingService.CancelUpcomingAsync).
            booking.HasOne(b => b.Session).WithMany().HasForeignKey(b => b.SessionId).OnDelete(DeleteBehavior.SetNull);
            booking.HasIndex(b => new { b.OrganizationId, b.CourseId });
            booking.HasOne(b => b.Student).WithMany().HasForeignKey(b => b.StudentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Charge>(charge =>
        {
            charge.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            charge.Property(c => c.Key).HasMaxLength(100);
            charge.Property(c => c.Description).HasMaxLength(200);
            charge.Property(c => c.ItemName).HasMaxLength(200);
            charge.Property(c => c.DiscountNote).HasMaxLength(300);
            charge.Property(c => c.CancelReason).HasMaxLength(RejectionReasons.MaxLength);
            charge.Property(c => c.BaseAmount).HasPrecision(10, 2);
            charge.Property(c => c.DiscountAmount).HasPrecision(10, 2);
            charge.Property(c => c.Amount).HasPrecision(10, 2);
            charge.HasIndex(c => new { c.OrganizationId, c.Key }).IsUnique().HasFilter("[Key] IS NOT NULL");
            charge.HasIndex(c => new { c.OrganizationId, c.DueOn });
            charge.HasIndex(c => c.StudentId);
            charge.HasOne(c => c.Organization).WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            charge.HasOne(c => c.Student).WithMany().HasForeignKey(c => c.StudentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Payment>(payment =>
        {
            payment.Property(p => p.Amount).HasPrecision(10, 2);
            payment.Property(p => p.Method).HasConversion<string>().HasMaxLength(20);
            payment.Property(p => p.Reference).HasMaxLength(100);
            payment.HasIndex(p => new { p.OrganizationId, p.PaidOn });
            payment.HasOne(p => p.Charge).WithMany(c => c.Payments).HasForeignKey(p => p.ChargeId).OnDelete(DeleteBehavior.Restrict);
            payment.HasOne(p => p.RecordedBy).WithMany().HasForeignKey(p => p.RecordedById).OnDelete(DeleteBehavior.SetNull);
        });
    }

    // Milestone 3. Sessions go with their group (the services delete them explicitly and notify the people involved);
    // a classroom with sessions can't be deleted.
    private static void ConfigureScheduling(ModelBuilder builder, bool sqlServer)
    {
        builder.Entity<ClassSession>(session =>
        {
            session.Property(s => s.Day).HasConversion<string>().HasMaxLength(10);
            session.HasIndex(s => new { s.OrganizationId, s.Day });
            session.HasOne(s => s.Group).WithMany(g => g.Sessions).HasForeignKey(s => s.GroupId)
                .OnDelete(DeleteBehavior.Restrict);
            session.HasOne(s => s.Classroom).WithMany().HasForeignKey(s => s.ClassroomId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TeacherAvailability>(availability =>
        {
            availability.Property(a => a.Day).HasConversion<string>().HasMaxLength(10);
            availability.HasIndex(a => new { a.TeacherId, a.OrganizationId });
            availability.HasOne(a => a.Organization).WithMany().HasForeignKey(a => a.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);
            availability.HasOne(a => a.Teacher).WithMany().HasForeignKey(a => a.TeacherId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Notification>(notification =>
        {
            notification.Property(n => n.Text).HasMaxLength(TextLimits.Long);
            notification.Property(n => n.Language).HasMaxLength(2);
            notification.Property(n => n.Url).HasMaxLength(300);
            notification.Property(n => n.Kind).HasConversion<string>().HasMaxLength(40);
            notification.HasIndex(n => new { n.UserId, n.ReadAt });
            notification.HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            notification.HasOne(n => n.Organization).WithMany().HasForeignKey(n => n.OrganizationId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Email notifications step 2: the outbox (EmailOutbox, EmailOutboxSender).
        builder.Entity<OutgoingEmail>(email =>
        {
            email.Property(e => e.To).HasMaxLength(256);
            email.Property(e => e.Subject).HasMaxLength(TextLimits.Long);
            email.Property(e => e.FromName).HasMaxLength(300);
            email.Property(e => e.ReplyTo).HasMaxLength(256);
            email.Property(e => e.Kind).HasConversion<string>().HasMaxLength(40);
            email.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
            // The worker's question every minute: what is due (Queued, or a claim that has run out) by now.
            email.HasIndex(e => new { e.Status, e.NextAttemptAt });
            // Step 6: the class changes that went out inside a row's email, read on every try of it.
            email.HasIndex(e => e.MergedIntoId);
            email.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            email.HasOne(e => e.Organization).WithMany().HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Email notifications step 5: the kinds of email a person turned off (EmailPreferenceService). One row per
        // person and kind; the key also answers NotificationService's "who of these people turned this kind off".
        builder.Entity<EmailPreference>(preference =>
        {
            preference.HasKey(p => new { p.UserId, p.Kind });
            preference.Property(p => p.Kind).HasConversion<string>().HasMaxLength(40);
            preference.HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Calendar milestone, step 2: one subscription link per person (CalendarFeedService). The feed finds its owner by
        // the token, so it has a unique index. An account deleted takes its link with it.
        builder.Entity<CalendarFeed>(feed =>
        {
            feed.HasKey(f => f.UserId);
            feed.Property(f => f.Token).HasMaxLength(64);
            // A token's case is part of it: SQL Server's default collation would match "aB" for "Ab", so the column
            // compares byte by byte (CalendarFeedService also compares the token found in full). SQLite already does.
            if (sqlServer)
            {
                feed.Property(f => f.Token).UseCollation("Latin1_General_BIN2");
            }
            feed.HasIndex(f => f.Token).IsUnique();
            feed.HasOne(f => f.User).WithOne().HasForeignKey<CalendarFeed>(f => f.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    // Milestone 2. Deletes are Restrict by default: the services remove dependent rows themselves and say so, so
    // nothing disappears silently, and SQL Server never sees two cascade paths into Enrolments.
    private static void ConfigureAdministration(ModelBuilder builder)
    {
        builder.Entity<OrganizationRules>(rules =>
        {
            rules.HasIndex(r => r.OrganizationId).IsUnique();
            rules.HasOne(r => r.Organization).WithOne().HasForeignKey<OrganizationRules>(r => r.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);
            // Flags as text too ("Monday, Tuesday"); EF parses the comma list back.
            rules.Property(r => r.TeachingDays).HasConversion<string>().HasMaxLength(100);
        });

        builder.Entity<Classroom>(classroom =>
        {
            classroom.Property(c => c.Name).HasMaxLength(100);
            classroom.Property(c => c.Notes).HasMaxLength(500);
            classroom.Property(c => c.Floor).HasConversion<string>().HasMaxLength(30);
            classroom.Property(c => c.Features).HasConversion<string>().HasMaxLength(300);
            classroom.HasIndex(c => new { c.OrganizationId, c.Name }).IsUnique();
            classroom.HasOne(c => c.Organization).WithMany().HasForeignKey(c => c.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Course>(course =>
        {
            course.Property(c => c.Name).HasMaxLength(150);
            course.Property(c => c.Description).HasMaxLength(500);
            course.Property(c => c.RequiredFeatures).HasConversion<string>().HasMaxLength(300);
            course.HasIndex(c => new { c.OrganizationId, c.Name }).IsUnique();
            course.HasOne(c => c.Organization).WithMany().HasForeignKey(c => c.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CourseTeacher>(teacher =>
        {
            teacher.HasKey(t => new { t.CourseId, t.TeacherId });
            teacher.HasOne(t => t.Course).WithMany(c => c.Teachers).HasForeignKey(t => t.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
            teacher.HasOne(t => t.Teacher).WithMany().HasForeignKey(t => t.TeacherId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CourseGroup>(group =>
        {
            group.Property(g => g.Name).HasMaxLength(50);
            group.HasIndex(g => new { g.CourseId, g.Name }).IsUnique();
            group.HasIndex(g => g.OrganizationId);
            group.HasOne(g => g.Course).WithMany(c => c.Groups).HasForeignKey(g => g.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            group.HasOne(g => g.Teacher).WithMany().HasForeignKey(g => g.TeacherId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Bundle>(bundle =>
        {
            bundle.Property(b => b.Name).HasMaxLength(150);
            bundle.Property(b => b.Description).HasMaxLength(500);
            bundle.HasIndex(b => new { b.OrganizationId, b.Name }).IsUnique();
            bundle.HasOne(b => b.Organization).WithMany().HasForeignKey(b => b.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<BundleCourse>(link =>
        {
            link.HasKey(l => new { l.BundleId, l.CourseId });
            link.HasOne(l => l.Bundle).WithMany(b => b.Courses).HasForeignKey(l => l.BundleId)
                .OnDelete(DeleteBehavior.Cascade);
            link.HasOne(l => l.Course).WithMany(c => c.Bundles).HasForeignKey(l => l.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Enrolment>(enrolment =>
        {
            // A student takes a course in one group only.
            enrolment.HasIndex(e => new { e.StudentId, e.CourseId }).IsUnique();
            enrolment.HasIndex(e => e.OrganizationId);
            enrolment.HasOne(e => e.Student).WithMany().HasForeignKey(e => e.StudentId)
                .OnDelete(DeleteBehavior.Restrict);
            enrolment.HasOne(e => e.Course).WithMany().HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            enrolment.HasOne(e => e.Group).WithMany(g => g.Enrolments).HasForeignKey(e => e.GroupId)
                .OnDelete(DeleteBehavior.Restrict);
            // Deleting a bundle keeps the places it gave; they just no longer say "via Year 1".
            enrolment.HasOne(e => e.Bundle).WithMany().HasForeignKey(e => e.BundleId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
