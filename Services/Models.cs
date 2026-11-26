using System.ComponentModel.DataAnnotations;
using Ticketera.Data;
namespace Ticketera.Services;
public record Actor(string Id, string Name, string Email, string Role)
{
    public bool IsAdmin => Role == Roles.Admin;
    public bool CanCreateTickets => IsAdmin || Role == Roles.Leader;
}
public class CompanyInput
{
    [Required(ErrorMessage = "Escribe el nombre de la empresa."), StringLength(160)] public string Name { get; set; } = "";
    [StringLength(1000)] public string Description { get; set; } = "";
}
public class ProjectInput
{
    public int CompanyId { get; set; }
    [Required(ErrorMessage = "Escribe el nombre del proyecto."), StringLength(160)] public string Name { get; set; } = "";
    [StringLength(2000)] public string Description { get; set; } = "";
    public string? LeaderId { get; set; }
}
public class TicketInput
{
    [Range(1, int.MaxValue, ErrorMessage = "Selecciona un proyecto.")] public int ProjectId { get; set; }
    [Required(ErrorMessage = "Escribe un título."), StringLength(180)] public string Title { get; set; } = "";
    [Required(ErrorMessage = "Describe el trabajo a realizar."), StringLength(6000)] public string Description { get; set; } = "";
    [Required(ErrorMessage = "Selecciona un consultor.")] public string ConsultantId { get; set; } = "";
    [Required(ErrorMessage = "Selecciona un auditor.")] public string AuditorId { get; set; } = "";
    [Range(typeof(decimal), "0.25", "100000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = "Las horas deben estar entre 0,25 y 100.000.")] public decimal AllocatedHours { get; set; } = 8;
    public TicketPriority Priority { get; set; } = TicketPriority.Normal;
    public DateOnly? DueDate { get; set; }
}
public class ProgressInput
{
    [Required(ErrorMessage = "Describe el avance o motivo."), StringLength(4000)] public string Body { get; set; } = "";
    [Range(typeof(decimal), "0", "10000")] public decimal Hours { get; set; }
}
public class UserInput
{
    [Required, StringLength(120)] public string FullName { get; set; } = "";
    [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
    [Required] public string Role { get; set; } = Roles.Consultant;
    [Required, MinLength(10), StringLength(128)] public string Password { get; set; } = "";
}
public record UserRow(string Id, string Name, string Email, string Role, bool Active);
public record CompanyRow(int Id, string Name, string Description, int Projects, int OpenTickets, bool HasLogo);
public record ProjectRow(int Id, int CompanyId, string Company, string Name, string Description, string? LeaderId, string Leader, int Tickets, int Closed, decimal Hours);
public record TicketRow(int Id, int ProjectId, string Company, string Project, string Title, string Consultant, string Auditor, decimal Hours, decimal LoggedHours, TicketStatus Status, TicketPriority Priority, DateOnly? DueDate, DateTime UpdatedAt);
public record TicketDetail(WorkTicket Ticket, List<TicketUpdate> Updates);
public record Dashboard(int Companies, int Projects, int Open, int Pending, int Closed, decimal Hours, decimal Logged, List<TicketRow> Recent);
public static class Display
{
    public static string Status(TicketStatus s) => s switch { TicketStatus.Open => "Abierto", TicketStatus.InProgress => "En curso", TicketStatus.ClosureRequested => "Cierre solicitado", _ => "Cerrado" };
    public static string Priority(TicketPriority p) => p switch { TicketPriority.Low => "Baja", TicketPriority.Normal => "Normal", TicketPriority.High => "Alta", _ => "Urgente" };
    public static string Kind(UpdateKind k) => k switch { UpdateKind.Progress => "Avance", UpdateKind.ClosureRequest => "Solicitud de cierre", UpdateKind.Closed => "Cierre aprobado", UpdateKind.ClosureRejected => "Cierre devuelto", UpdateKind.Reopened => "Reabierto", _ => "Asignación actualizada" };
    public static string Initials(string name) => string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => x[0])).ToUpperInvariant();
    public static DateTime Local(DateTime date) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(date, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById("America/Santiago"));
}

