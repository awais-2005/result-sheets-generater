using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ResultSheetGenerator.Entities;

namespace ResultSheetGenerator.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<TemplateEntity> Templates => Set<TemplateEntity>();
    public DbSet<CloEntity> Clos => Set<CloEntity>();
    public DbSet<ItemEntity> Items => Set<ItemEntity>();
    public DbSet<GradeBandEntity> GradeBands => Set<GradeBandEntity>();
    public DbSet<ResultSessionEntity> ResultSessions => Set<ResultSessionEntity>();
    public DbSet<StudentEntity> Students => Set<StudentEntity>();
    public DbSet<StudentMarkEntity> StudentMarks => Set<StudentMarkEntity>();
    public DbSet<ChatMessageEntity> ChatMessages => Set<ChatMessageEntity>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.FullName).HasMaxLength(150);
        });

        b.Entity<TemplateEntity>(e =>
        {
            e.ToTable("Templates");
            e.HasKey(t => t.Id);
            // Ids are created in code. Without this, EF treats a new row that already has an id as an existing one when it
            // finds it through a navigation property, and tries to UPDATE it.
            e.Property(t => t.Id).ValueGeneratedNever();
            e.Property(t => t.Name).HasMaxLength(200).IsRequired();
            e.Property(t => t.University).HasMaxLength(200);
            e.Property(t => t.Faculty).HasMaxLength(200);
            e.Property(t => t.Department).HasMaxLength(200);
            e.Property(t => t.ClassName).HasMaxLength(100);
            e.Property(t => t.Semester).HasMaxLength(100);
            e.Property(t => t.Batch).HasMaxLength(100);
            e.Property(t => t.Session).HasMaxLength(100);
            e.Property(t => t.Subject).HasMaxLength(200);
            e.Property(t => t.Teacher).HasMaxLength(150);
            e.Property(t => t.CrHrs).HasMaxLength(50);
            e.Property(t => t.SectionMarksJson).IsRequired();
            e.HasOne(t => t.Owner).WithMany().HasForeignKey(t => t.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(t => new { t.OwnerId, t.IsSnapshot, t.Name });
        });

        b.Entity<CloEntity>(e =>
        {
            e.ToTable("Clos");
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.Plo).HasMaxLength(100);
            e.Property(c => c.KindWeightsJson).IsRequired();
            e.HasOne(c => c.Template).WithMany(t => t.Clos).HasForeignKey(c => c.TemplateId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ItemEntity>(e =>
        {
            e.ToTable("Items");
            e.Property(i => i.Id).ValueGeneratedNever();
            e.Property(i => i.Name).HasMaxLength(150).IsRequired();
            e.Property(i => i.Kind).HasConversion<string>().HasMaxLength(20);
            e.HasOne(i => i.Clo).WithMany(c => c.Items).HasForeignKey(i => i.CloId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<GradeBandEntity>(e =>
        {
            e.ToTable("GradeBands");
            e.Property(g => g.Grade).HasMaxLength(10).IsRequired();
            e.HasOne(g => g.Template).WithMany(t => t.Grades).HasForeignKey(g => g.TemplateId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ResultSessionEntity>(e =>
        {
            e.ToTable("ResultSessions");
            e.Property(r => r.Id).ValueGeneratedNever();
            e.Property(r => r.Title).HasMaxLength(200).IsRequired();
            e.HasOne(r => r.Owner).WithMany().HasForeignKey(r => r.OwnerId).OnDelete(DeleteBehavior.Restrict);
            // The sheet's template copy is removed explicitly by the store when the sheet is deleted.
            e.HasOne(r => r.Template).WithMany().HasForeignKey(r => r.TemplateId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(r => new { r.OwnerId, r.UpdatedUtc });
        });

        b.Entity<StudentEntity>(e =>
        {
            e.ToTable("Students");
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.Roll).HasMaxLength(50);
            e.Property(s => s.Name).HasMaxLength(200);
            e.HasOne(s => s.ResultSession).WithMany(r => r.Students).HasForeignKey(s => s.ResultSessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => new { s.ResultSessionId, s.Position });
        });

        b.Entity<StudentMarkEntity>(e =>
        {
            e.ToTable("StudentMarks");
            e.HasKey(m => new { m.StudentId, m.ItemId });
            e.HasOne(m => m.Student).WithMany(s => s.Marks).HasForeignKey(m => m.StudentId).OnDelete(DeleteBehavior.Cascade);
            // NoAction: SQL Server rejects a second cascade path (Student and Item both lead here).
            e.HasOne(m => m.Item).WithMany().HasForeignKey(m => m.ItemId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<ChatMessageEntity>(e =>
        {
            e.ToTable("ChatMessages");
            e.Property(m => m.Id).ValueGeneratedNever();
            e.Property(m => m.Role).HasMaxLength(10).IsRequired();
            e.Property(m => m.ChangeStatus).HasMaxLength(20);
            e.HasOne(m => m.ResultSession).WithMany(r => r.Messages).HasForeignKey(m => m.ResultSessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(m => new { m.ResultSessionId, m.CreatedUtc });
        });
    }
}
