using System.ComponentModel.DataAnnotations;
namespace Ticketera.Data;
public static class Roles
{
    public const string Admin = "Administrador", Consultant = "Consultor", Auditor = "Auditor", Leader = "Líder";
    public static readonly string[] All = [Admin, Consultant, Auditor, Leader];
}
public enum TicketStatus { Open, InProgress, ClosureRequested, Closed }
public enum TicketPriority { Low, Normal, High, Urgent }
public enum UpdateKind { Progress, ClosureRequest, Closed, ClosureRejected, Reopened, Assignment }
public class Company
{
    public int Id { get; set; }
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(1000)] public string Description { get; set; } = "";
    public byte[]? Logo { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<Project> Projects { get; set; } = [];
}
public class Project
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(2000)] public string Description { get; set; } = "";
    public string? LeaderId { get; set; }
    public ApplicationUser? Leader { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<WorkTicket> Tickets { get; set; } = [];
}
public class WorkTicket
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    [MaxLength(180)] public string Title { get; set; } = "";
    [MaxLength(6000)] public string Description { get; set; } = "";
    public string ConsultantId { get; set; } = "";
    public ApplicationUser Consultant { get; set; } = null!;
    public string AuditorId { get; set; } = "";
    public ApplicationUser Auditor { get; set; } = null!;
    public string CreatedById { get; set; } = "";
    public ApplicationUser CreatedBy { get; set; } = null!;
    public decimal AllocatedHours { get; set; }
    public TicketStatus Status { get; set; }
    public TicketPriority Priority { get; set; } = TicketPriority.Normal;
    public DateOnly? DueDate { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
    public uint Version { get; set; }
    public List<TicketUpdate> Updates { get; set; } = [];
}
public class TicketUpdate
{
    public long Id { get; set; }
    public int TicketId { get; set; }
    public WorkTicket Ticket { get; set; } = null!;
    public string AuthorId { get; set; } = "";
    public ApplicationUser Author { get; set; } = null!;
    [MaxLength(4000)] public string Body { get; set; } = "";
    public decimal Hours { get; set; }
    public UpdateKind Kind { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public class AuditEvent
{
    public long Id { get; set; }
    public string ActorId { get; set; } = "";
    public ApplicationUser Actor { get; set; } = null!;
    [MaxLength(80)] public string Action { get; set; } = "";
    [MaxLength(100)] public string Resource { get; set; } = "";
    [MaxLength(500)] public string Detail { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
