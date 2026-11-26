using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Ticketera.Data;
namespace Ticketera.Services;
public class PortalException(string message) : Exception(message);

public class PortalService(IDbContextFactory<ApplicationDbContext> factory, AuthenticationStateProvider auth, IServiceScopeFactory scopes, IHttpContextAccessor http)
{
    public async Task<Actor> CurrentAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await ActorAsync(db);
    }
    private async Task<Actor> ActorAsync(ApplicationDbContext db)
    {
        ClaimsPrincipal principal;
        try { principal = (await auth.GetAuthenticationStateAsync()).User; }
        catch (InvalidOperationException) { principal = http.HttpContext?.User ?? new ClaimsPrincipal(); }
        var id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = id == null ? null : await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (principal.Identity?.IsAuthenticated != true || user is null || !user.IsActive || user.MustChangePassword || user.SecurityStamp != principal.FindFirstValue("AspNet.Identity.SecurityStamp"))
            throw new PortalException("Tu sesión ya no es válida. Ingresa nuevamente o actualiza tu contraseña.");
        var role = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == id select r.Name).SingleOrDefaultAsync();
        if (role is null || !Roles.All.Contains(role)) throw new PortalException("Tu cuenta no tiene un perfil asignado.");
        return new(user.Id, user.FullName, user.Email!, role);
    }
    private static void Admin(Actor a) { if (!a.IsAdmin) throw new PortalException("Esta acción requiere un administrador."); }
    private static void Validate(object input) => Validator.ValidateObject(input, new ValidationContext(input), true);
    private static IQueryable<WorkTicket> VisibleTickets(ApplicationDbContext db, Actor a) => a.IsAdmin ? db.Tickets : a.Role == Roles.Leader ? db.Tickets.Where(t => t.Project.LeaderId == a.Id) : db.Tickets.Where(t => t.ConsultantId == a.Id || t.AuditorId == a.Id);
    private static IQueryable<Project> VisibleProjects(ApplicationDbContext db, Actor a) => a.IsAdmin ? db.Projects : a.Role == Roles.Leader ? db.Projects.Where(p => p.LeaderId == a.Id) : db.Projects.Where(p => p.Tickets.Any(t => t.ConsultantId == a.Id || t.AuditorId == a.Id));
    private static IQueryable<TicketRow> Rows(IQueryable<WorkTicket> q) => q.Select(t => new TicketRow(t.Id, t.ProjectId, t.Project.Company.Name, t.Project.Name, t.Title, t.Consultant.FullName, t.Auditor.FullName, t.AllocatedHours, t.Updates.Sum(u => (decimal?)u.Hours) ?? 0, t.Status, t.Priority, t.DueDate, t.UpdatedAt));
    private static void Audit(ApplicationDbContext db, Actor a, string action, string resource, string detail = "") => db.AuditEvents.Add(new() { ActorId = a.Id, Action = action, Resource = resource, Detail = detail });
    private static async Task Save(ApplicationDbContext db)
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw new PortalException("Otra persona actualizó este registro. Recarga la página y vuelve a intentarlo."); }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { throw new PortalException("Ya existe un registro con ese nombre o correo."); }
    }
    public async Task<Dashboard> DashboardAsync()
    {
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db);
        var q = VisibleTickets(db, a).AsNoTracking(); var p = VisibleProjects(db, a);
        return new(await p.Select(x => x.CompanyId).Distinct().CountAsync() + (a.IsAdmin ? await db.Companies.CountAsync(c => !c.Projects.Any()) : 0), await p.CountAsync(), await q.CountAsync(x => x.Status == TicketStatus.Open || x.Status == TicketStatus.InProgress), await q.CountAsync(x => x.Status == TicketStatus.ClosureRequested), await q.CountAsync(x => x.Status == TicketStatus.Closed), await q.SumAsync(x => (decimal?)x.AllocatedHours) ?? 0, await q.SelectMany(x => x.Updates).SumAsync(x => (decimal?)x.Hours) ?? 0, await Rows(q.OrderByDescending(x => x.UpdatedAt).Take(6)).ToListAsync());
    }
    public async Task<List<CompanyRow>> CompaniesAsync(string search = "")
    {
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db); var p = VisibleProjects(db, a);
        var q = db.Companies.AsNoTracking().Where(c => a.IsAdmin || p.Any(x => x.CompanyId == c.Id));
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(x => EF.Functions.ILike(x.Name, "%" + search.Trim() + "%"));
        var tickets = VisibleTickets(db, a);
        return await q.OrderBy(c => c.Name).Select(c => new CompanyRow(c.Id, c.Name, c.Description, p.Count(x => x.CompanyId == c.Id), tickets.Count(t => t.Project.CompanyId == c.Id && t.Status != TicketStatus.Closed), c.Logo != null)).ToListAsync();
    }
    public async Task<CompanyRow> CompanyAsync(int id)
    {
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db); var p = VisibleProjects(db, a); var tickets = VisibleTickets(db, a);
        return await db.Companies.AsNoTracking().Where(c => c.Id == id && (a.IsAdmin || p.Any(x => x.CompanyId == c.Id))).Select(c => new CompanyRow(c.Id, c.Name, c.Description, p.Count(x => x.CompanyId == c.Id), tickets.Count(t => t.Project.CompanyId == c.Id && t.Status != TicketStatus.Closed), c.Logo != null)).SingleOrDefaultAsync() ?? throw new PortalException("Empresa no encontrada o sin acceso.");
    }
    public async Task<byte[]?> LogoAsync(int id)
    {
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db);
        var p = VisibleProjects(db, a);
        return await db.Companies.Where(c => c.Id == id && (a.IsAdmin || p.Any(x => x.CompanyId == c.Id))).Select(c => c.Logo).FirstOrDefaultAsync();
    }
    public async Task<int> SaveCompanyAsync(CompanyInput input, byte[]? image, int? id = null)
    {
        Validate(input); await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db); Admin(a);
        var c = id.HasValue ? await db.Companies.FindAsync(id.Value) ?? throw new PortalException("Empresa no encontrada.") : new Company();
        c.Name = input.Name.Trim(); c.Description = input.Description.Trim();
        if (image != null) c.Logo = NormalizeImage(image);
        if (!id.HasValue) db.Companies.Add(c);
        await using var tx = await db.Database.BeginTransactionAsync(); await Save(db);
        Audit(db, a, id.HasValue ? "Empresa actualizada" : "Empresa creada", $"empresa:{c.Id}", c.Name); await Save(db); await tx.CommitAsync(); return c.Id;
    }
    public static byte[] NormalizeImage(byte[] image)
    {
        if (image.Length > 2 * 1024 * 1024) throw new PortalException("La imagen debe pesar como máximo 2 MB.");
        using var data = SKData.CreateCopy(image); using var codec = SKCodec.Create(data);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp) || codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > 16_000_000)
            throw new PortalException("Usa una imagen PNG, JPG o WebP válida de hasta 16 megapíxeles.");
        using var bitmap = SKBitmap.Decode(codec) ?? throw new PortalException("No se pudo leer la imagen.");
        var ratio = Math.Min(1d, 320d / Math.Max(bitmap.Width, bitmap.Height));
        using var thumb = new SKBitmap(new SKImageInfo(Math.Max(1, (int)(bitmap.Width * ratio)), Math.Max(1, (int)(bitmap.Height * ratio))));
        using var canvas = new SKCanvas(thumb); canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(bitmap, new SKRect(0, 0, thumb.Width, thumb.Height), new SKSamplingOptions(SKFilterMode.Linear));
        using var normalized = SKImage.FromBitmap(thumb); using var encoded = normalized.Encode(SKEncodedImageFormat.Png, 100); return encoded.ToArray();
    }
    public async Task<List<ProjectRow>> ProjectsAsync(int? companyId = null)
    {
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db); var q = VisibleProjects(db, a).AsNoTracking();
        if (companyId.HasValue) q = q.Where(x => x.CompanyId == companyId);
        var tickets = VisibleTickets(db, a);
        return await q.OrderBy(x => x.Name).Select(x => new ProjectRow(x.Id, x.CompanyId, x.Company.Name, x.Name, x.Description, x.LeaderId, x.Leader == null ? "Sin líder asignado" : x.Leader.FullName, tickets.Count(t => t.ProjectId == x.Id), tickets.Count(t => t.ProjectId == x.Id && t.Status == TicketStatus.Closed), tickets.Where(t => t.ProjectId == x.Id).Sum(t => (decimal?)t.AllocatedHours) ?? 0)).ToListAsync();
    }
    public async Task<int> SaveProjectAsync(ProjectInput input, int? id = null)
    {
        Validate(input); await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db); Admin(a);
        if (!await db.Companies.AnyAsync(x => x.Id == input.CompanyId)) throw new PortalException("Empresa no encontrada.");
        if (!string.IsNullOrEmpty(input.LeaderId)) await RequireRole(db, input.LeaderId, Roles.Leader);
        var p = id.HasValue ? await db.Projects.FindAsync(id.Value) ?? throw new PortalException("Proyecto no encontrado.") : new Project();
        if (id.HasValue && p.CompanyId != input.CompanyId) throw new PortalException("No se puede cambiar la empresa del proyecto.");
        p.CompanyId = input.CompanyId; p.Name = input.Name.Trim(); p.Description = input.Description.Trim(); p.LeaderId = string.IsNullOrEmpty(input.LeaderId) ? null : input.LeaderId;
        if (!id.HasValue) db.Projects.Add(p);
        await using var tx = await db.Database.BeginTransactionAsync(); await Save(db); Audit(db, a, id.HasValue ? "Proyecto actualizado" : "Proyecto creado", $"proyecto:{p.Id}", p.Name); await Save(db); await tx.CommitAsync(); return p.Id;
    }
    private static async Task RequireRole(ApplicationDbContext db, string id, string role)
    {
        if (!await (from u in db.Users join ur in db.UserRoles on u.Id equals ur.UserId join r in db.Roles on ur.RoleId equals r.Id where u.Id == id && u.IsActive && r.Name == role select u.Id).AnyAsync()) throw new PortalException($"Selecciona un usuario activo con perfil {role}.");
    }
    public async Task<(List<TicketRow> Rows, int Total)> TicketsAsync(string search = "", TicketStatus? status = null, int? projectId = null, int page = 1)
    {
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db); var q = VisibleTickets(db, a).AsNoTracking();
        if (status.HasValue) q = q.Where(t => t.Status == status);
        if (projectId.HasValue) q = q.Where(t => t.ProjectId == projectId);
        if (!string.IsNullOrWhiteSpace(search)) { var term = "%" + search.Trim() + "%"; q = q.Where(t => EF.Functions.ILike(t.Title, term) || EF.Functions.ILike(t.Project.Company.Name, term) || EF.Functions.ILike(t.Project.Name, term)); }
        var total = await q.CountAsync(); return (await Rows(q.OrderByDescending(t => t.UpdatedAt).ThenByDescending(t => t.Id).Skip((Math.Max(1, page) - 1) * 20).Take(20)).ToListAsync(), total);
    }
    public async Task<TicketDetail> TicketAsync(int id)
    {
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db);
        var t = await VisibleTickets(db, a).AsNoTracking().Include(t => t.Project).ThenInclude(p => p.Company).Include(t => t.Consultant).Include(t => t.Auditor).Include(t => t.CreatedBy).SingleOrDefaultAsync(t => t.Id == id) ?? throw new PortalException("Ticket no encontrado o sin acceso.");
        var updates = await db.TicketUpdates.AsNoTracking().Include(x => x.Author).Where(x => x.TicketId == id).OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToListAsync(); return new(t, updates);
    }
    public async Task<int> CreateTicketAsync(TicketInput input)
    {
        Validate(input); if (!Enum.IsDefined(input.Priority)) throw new PortalException("Prioridad inválida.");
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db);
        var p = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == input.ProjectId) ?? throw new PortalException("Proyecto no encontrado.");
        if (!a.IsAdmin && (a.Role != Roles.Leader || p.LeaderId != a.Id)) throw new PortalException("Solo puedes crear tickets en tus proyectos asignados.");
        await RequireRole(db, input.ConsultantId, Roles.Consultant); await RequireRole(db, input.AuditorId, Roles.Auditor);
        if (input.ConsultantId == input.AuditorId) throw new PortalException("El consultor y el auditor deben ser personas diferentes.");
        var t = new WorkTicket { ProjectId = input.ProjectId, Title = input.Title.Trim(), Description = input.Description.Trim(), ConsultantId = input.ConsultantId, AuditorId = input.AuditorId, AllocatedHours = decimal.Round(input.AllocatedHours, 2), Priority = input.Priority, DueDate = input.DueDate, CreatedById = a.Id };
        await using var tx = await db.Database.BeginTransactionAsync(); db.Tickets.Add(t); await Save(db); Audit(db, a, "Ticket creado", $"ticket:{t.Id}", t.Title); await Save(db); await tx.CommitAsync(); return t.Id;
    }
    public async Task UpdateTicketAsync(int id, ProgressInput input, UpdateKind kind, uint version)
    {
        Validate(input); await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db);
        var t = await VisibleTickets(db, a).SingleOrDefaultAsync(x => x.Id == id) ?? throw new PortalException("Ticket no encontrado o sin acceso.");
        if (t.Version != version) throw new PortalException("El ticket cambió desde que lo abriste. Recarga antes de continuar.");
        bool assigned = t.ConsultantId == a.Id || t.AuditorId == a.Id;
        switch (kind)
        {
            case UpdateKind.Progress:
                if (!a.IsAdmin && !assigned) throw new PortalException("Solo los responsables pueden registrar avances.");
                if (t.Status is TicketStatus.Closed or TicketStatus.ClosureRequested) throw new PortalException("El ticket no acepta avances mientras está cerrado o esperando aprobación.");
                t.Status = TicketStatus.InProgress; break;
            case UpdateKind.ClosureRequest:
                if (!assigned) throw new PortalException("Solo el consultor o auditor asignado puede solicitar el cierre.");
                if (t.Status is TicketStatus.Closed or TicketStatus.ClosureRequested) throw new PortalException("Este ticket ya está cerrado o tiene una solicitud pendiente.");
                t.Status = TicketStatus.ClosureRequested; break;
            case UpdateKind.Closed:
            case UpdateKind.ClosureRejected:
                Admin(a); if (t.Status != TicketStatus.ClosureRequested) throw new PortalException("No hay una solicitud de cierre pendiente.");
                t.Status = kind == UpdateKind.Closed ? TicketStatus.Closed : TicketStatus.InProgress; t.ClosedAt = kind == UpdateKind.Closed ? DateTime.UtcNow : null; break;
            case UpdateKind.Reopened:
                Admin(a); if (t.Status != TicketStatus.Closed) throw new PortalException("El ticket no está cerrado."); t.Status = TicketStatus.InProgress; t.ClosedAt = null; break;
            default: throw new PortalException("Acción inválida.");
        }
        if (kind != UpdateKind.Progress && input.Hours != 0) throw new PortalException("Las horas se registran únicamente con un avance.");
        t.UpdatedAt = DateTime.UtcNow;
        db.TicketUpdates.Add(new() { TicketId = id, AuthorId = a.Id, Body = input.Body.Trim(), Hours = decimal.Round(input.Hours, 2), Kind = kind });
        Audit(db, a, Display.Kind(kind), $"ticket:{id}"); await Save(db);
    }
    public async Task ReassignAsync(int id, string consultantId, string auditorId, decimal hours, uint version)
    {
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db); Admin(a);
        var t = await db.Tickets.FindAsync(id) ?? throw new PortalException("Ticket no encontrado.");
        if (t.Version != version || t.Status == TicketStatus.Closed) throw new PortalException("El ticket cambió o está cerrado. Recarga para continuar.");
        await RequireRole(db, consultantId, Roles.Consultant); await RequireRole(db, auditorId, Roles.Auditor);
        if (hours < .25m || hours > 100000 || consultantId == auditorId) throw new PortalException("Revisa los responsables y las horas asignadas.");
        t.ConsultantId = consultantId; t.AuditorId = auditorId; t.AllocatedHours = decimal.Round(hours, 2); t.UpdatedAt = DateTime.UtcNow;
        db.TicketUpdates.Add(new() { TicketId = id, AuthorId = a.Id, Kind = UpdateKind.Assignment, Body = "El administrador actualizó los responsables y el presupuesto de horas." });
        Audit(db, a, "Ticket reasignado", $"ticket:{id}"); await Save(db);
    }
    public async Task<List<UserRow>> UsersAsync(bool onlyActive = false)
    {
        await using var db = await factory.CreateDbContextAsync(); var a = await ActorAsync(db);
        if (!a.IsAdmin && a.Role != Roles.Leader) throw new PortalException("No tienes acceso al directorio de usuarios.");
        return await (from u in db.Users join ur in db.UserRoles on u.Id equals ur.UserId join r in db.Roles on ur.RoleId equals r.Id where (!onlyActive && a.IsAdmin) || u.IsActive orderby u.FullName select new UserRow(u.Id, u.FullName, u.Email!, r.Name!, u.IsActive)).ToListAsync();
    }
    private static void IdentityOk(IdentityResult result) { if (!result.Succeeded) throw new PortalException(string.Join(" ", result.Errors.Select(e => e.Code switch { "DuplicateUserName" or "DuplicateEmail" => "Ese correo ya está registrado.", "PasswordTooShort" => "La contraseña debe tener al menos 10 caracteres.", "PasswordRequiresNonAlphanumeric" or "PasswordRequiresUpper" or "PasswordRequiresLower" or "PasswordRequiresDigit" => "Usa mayúsculas, minúsculas, números y un símbolo.", _ => "No fue posible guardar el usuario. Revisa sus datos." }))); }
    public async Task CreateUserAsync(UserInput input)
    {
        Validate(input); if (!Roles.All.Contains(input.Role)) throw new PortalException("Perfil inválido.");
        await using var check = await factory.CreateDbContextAsync(); var a = await ActorAsync(check); Admin(a);
        await using var scope = scopes.CreateAsyncScope(); var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        var u = new ApplicationUser { FullName = input.FullName.Trim(), UserName = input.Email.Trim(), Email = input.Email.Trim(), EmailConfirmed = true, MustChangePassword = true };
        IdentityOk(await manager.CreateAsync(u, input.Password)); IdentityOk(await manager.AddToRoleAsync(u, input.Role));
        Audit(db, a, "Usuario creado", $"usuario:{u.Id}", input.Role); await Save(db); await tx.CommitAsync();
    }
    public async Task SetUserActiveAsync(string id, bool active)
    {
        await using var check = await factory.CreateDbContextAsync(); var a = await ActorAsync(check); Admin(a);
        if (id == a.Id) throw new PortalException("No puedes desactivar tu propia cuenta.");
        await using var scope = scopes.CreateAsyncScope(); var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var u = await manager.FindByIdAsync(id) ?? throw new PortalException("Usuario no encontrado.");
        // Historical authors remain intact; inactive accounts lose access immediately.
        if (!active && (await manager.IsInRoleAsync(u, Roles.Admin)) && await (from user in db.Users join ur in db.UserRoles on user.Id equals ur.UserId join r in db.Roles on ur.RoleId equals r.Id where user.IsActive && r.Name == Roles.Admin select user.Id).CountAsync() <= 1) throw new PortalException("Debe existir al menos un administrador activo.");
        u.IsActive = active; IdentityOk(await manager.UpdateAsync(u)); IdentityOk(await manager.UpdateSecurityStampAsync(u));
        Audit(db, a, active ? "Usuario reactivado" : "Usuario eliminado del acceso", $"usuario:{id}"); await Save(db); await tx.CommitAsync();
    }
    public async Task ResetPasswordAsync(string id, string password)
    {
        if (password.Length is < 10 or > 128) throw new PortalException("La contraseña debe tener entre 10 y 128 caracteres.");
        await using var check = await factory.CreateDbContextAsync(); var a = await ActorAsync(check); Admin(a);
        if (id == a.Id) throw new PortalException("Cambia tu propia contraseña desde Seguridad.");
        await using var scope = scopes.CreateAsyncScope(); var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(); var u = await manager.FindByIdAsync(id) ?? throw new PortalException("Usuario no encontrado.");
        IdentityOk(await manager.ResetPasswordAsync(u, await manager.GeneratePasswordResetTokenAsync(u), password)); u.MustChangePassword = true; IdentityOk(await manager.UpdateAsync(u));
        Audit(db, a, "Contraseña restablecida", $"usuario:{id}"); await Save(db); await tx.CommitAsync();
    }
    public async Task<List<AuditEvent>> AuditAsync(int page = 1)
    {
        await using var db = await factory.CreateDbContextAsync(); Admin(await ActorAsync(db));
        return await db.AuditEvents.AsNoTracking().Include(x => x.Actor).OrderByDescending(x => x.Id).Skip((Math.Max(1, page) - 1) * 30).Take(30).ToListAsync();
    }
}
