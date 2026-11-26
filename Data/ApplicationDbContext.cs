using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Ticketera.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<WorkTicket> Tickets => Set<WorkTicket>();
    public DbSet<TicketUpdate> TicketUpdates => Set<TicketUpdate>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<ApplicationUser>().HasIndex(x => x.NormalizedEmail).IsUnique();
        b.Entity<Company>().HasIndex(x => x.Name).IsUnique();
        b.Entity<Project>().HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
        b.Entity<Project>().HasOne(x => x.Company).WithMany(x => x.Projects).HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Project>().HasOne(x => x.Leader).WithMany().HasForeignKey(x => x.LeaderId).OnDelete(DeleteBehavior.Restrict);
        var t = b.Entity<WorkTicket>();
        t.HasOne(x => x.Project).WithMany(x => x.Tickets).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        t.HasOne(x => x.Consultant).WithMany().HasForeignKey(x => x.ConsultantId).OnDelete(DeleteBehavior.Restrict);
        t.HasOne(x => x.Auditor).WithMany().HasForeignKey(x => x.AuditorId).OnDelete(DeleteBehavior.Restrict);
        t.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        t.Property(x => x.AllocatedHours).HasPrecision(10, 2);
        t.Property(x => x.Version).IsRowVersion();
        t.HasIndex(x => new { x.ProjectId, x.Status, x.UpdatedAt });
        t.HasIndex(x => new { x.ConsultantId, x.Status });
        t.HasIndex(x => new { x.AuditorId, x.Status });
        t.HasIndex(x => new { x.Status, x.DueDate });
        t.ToTable(table => { table.HasCheckConstraint("CK_Ticket_Hours", "\"AllocatedHours\" > 0 AND \"AllocatedHours\" <= 100000"); table.HasCheckConstraint("CK_Ticket_Assignees", "\"ConsultantId\" <> \"AuditorId\""); table.HasCheckConstraint("CK_Ticket_Status", "\"Status\" BETWEEN 0 AND 3"); });
        b.Entity<TicketUpdate>().HasOne(x => x.Ticket).WithMany(x => x.Updates).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TicketUpdate>().HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TicketUpdate>().Property(x => x.Hours).HasPrecision(10, 2);
        b.Entity<TicketUpdate>().HasIndex(x => new { x.TicketId, x.CreatedAt });
        b.Entity<TicketUpdate>().ToTable(table => table.HasCheckConstraint("CK_Update_Hours", "\"Hours\" >= 0 AND \"Hours\" <= 10000"));
        b.Entity<AuditEvent>().HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AuditEvent>().HasIndex(x => x.CreatedAt);
    }
}
