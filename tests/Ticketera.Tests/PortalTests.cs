using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SkiaSharp;
using Ticketera.Data;
using Ticketera.Services;
namespace Ticketera.Tests;

[CollectionDefinition("PostgreSQL", DisableParallelization = true)]
public class DatabaseCollection : ICollectionFixture<DatabaseFixture>;

public sealed class TestAuth : AuthenticationStateProvider
{
    public ClaimsPrincipal Principal { get; set; } = new(new ClaimsIdentity());
    public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(Principal));
}
public sealed class DatabaseFixture : IAsyncLifetime
{
    public ServiceProvider Services { get; private set; } = default!;
    private string connection = "";
    private readonly string schema = "test_" + Guid.NewGuid().ToString("N");
    public readonly Dictionary<string, string> Users = [];
    public string ScopedConnection { get; private set; } = "";
    public async Task InitializeAsync()
    {
        connection = Environment.GetEnvironmentVariable("TICKETERA_TEST_CONNECTION") ?? throw new InvalidOperationException("Configura TICKETERA_TEST_CONNECTION para ejecutar las pruebas PostgreSQL en un esquema temporal aislado.");
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", c); await create.ExecuteNonQueryAsync();
        var cs = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema }.ConnectionString;
        ScopedConnection = cs;
        var services = new ServiceCollection(); services.AddLogging(); services.AddDataProtection(); services.AddHttpContextAccessor();
        services.AddSingleton<TestAuth>(); services.AddSingleton<AuthenticationStateProvider>(s => s.GetRequiredService<TestAuth>());
        services.AddDbContextFactory<ApplicationDbContext>(o => o.UseNpgsql(cs, n => n.MigrationsHistoryTable("__EFMigrationsHistory", schema)));
        services.AddIdentityCore<ApplicationUser>(o => { o.Password.RequiredLength = 10; o.User.RequireUniqueEmail = true; o.Stores.SchemaVersion = IdentitySchemaVersions.Version3; }).AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
        services.AddScoped<PortalService>(); Services = services.BuildServiceProvider();
        await using var scope = Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(); await db.Database.MigrateAsync();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>(); var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        foreach (var r in Roles.All) Assert.True((await roles.CreateAsync(new(r))).Succeeded);
        foreach (var name in new[] { "admin", "consultor", "auditor", "lider", "otro", "lider2" })
        {
            var user = new ApplicationUser { UserName = name + "@test.invalid", Email = name + "@test.invalid", FullName = "Prueba " + name, EmailConfirmed = true };
            Assert.True((await manager.CreateAsync(user, "Temporal.Test123*")).Succeeded);
            Assert.True((await manager.AddToRoleAsync(user, name switch { "admin" => Roles.Admin, "auditor" => Roles.Auditor, "lider" or "lider2" => Roles.Leader, _ => Roles.Consultant })).Succeeded); Users.Add(name, user.Id);
        }
    }
    public async Task Act(string name)
    {
        await using var scope = Services.CreateAsyncScope(); var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(); var user = await manager.FindByIdAsync(Users[name]);
        Services.GetRequiredService<TestAuth>().Principal = new(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user!.Id), new("AspNet.Identity.SecurityStamp", user.SecurityStamp!)], "test"));
    }
    public async Task<(int Company, int Project, int Ticket)> NewTicket()
    {
        await Act("admin"); await using var scope = Services.CreateAsyncScope(); var portal = scope.ServiceProvider.GetRequiredService<PortalService>();
        var company = await portal.SaveCompanyAsync(new() { Name = "Empresa " + Guid.NewGuid().ToString("N") }, null);
        var project = await portal.SaveProjectAsync(new() { CompanyId = company, Name = "Proyecto", LeaderId = Users["lider"] });
        var ticket = await portal.CreateTicketAsync(Input(project)); return (company, project, ticket);
    }
    public TicketInput Input(int project) => new() { ProjectId = project, Title = "Implementar integración", Description = "Trabajo de prueba", ConsultantId = Users["consultor"], AuditorId = Users["auditor"], AllocatedHours = 8 };
    public async Task DisposeAsync()
    {
        if (Services != null) await Services.DisposeAsync();
        if (string.IsNullOrEmpty(connection)) return;
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        // Only this fixture's generated schema is removed. Application data is untouched.
        await using var drop = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE", c); await drop.ExecuteNonQueryAsync();
    }
}

[Collection("PostgreSQL")]
public class PortalTests(DatabaseFixture f)
{
    [Fact] public async Task CompleteLifecyclePersistsHoursAndAudit()
    {
        var ids = await f.NewTicket(); using var scope = f.Services.CreateScope(); var p = scope.ServiceProvider.GetRequiredService<PortalService>();
        await f.Act("consultor"); var detail = await p.TicketAsync(ids.Ticket);
        await p.UpdateTicketAsync(ids.Ticket, new() { Body = "Integración completada", Hours = 3.25m }, UpdateKind.Progress, detail.Ticket.Version);
        detail = await p.TicketAsync(ids.Ticket); Assert.Equal(TicketStatus.InProgress, detail.Ticket.Status); Assert.Equal(3.25m, detail.Updates.Sum(x => x.Hours));
        await f.Act("auditor"); await p.UpdateTicketAsync(ids.Ticket, new() { Body = "Revisión aprobada" }, UpdateKind.ClosureRequest, detail.Ticket.Version);
        detail = await p.TicketAsync(ids.Ticket); Assert.Equal(TicketStatus.ClosureRequested, detail.Ticket.Status);
        await Assert.ThrowsAsync<PortalException>(() => p.UpdateTicketAsync(ids.Ticket, new() { Body = "Intento no autorizado" }, UpdateKind.Closed, detail.Ticket.Version));
        await f.Act("admin"); await p.UpdateTicketAsync(ids.Ticket, new() { Body = "Cierre confirmado" }, UpdateKind.Closed, detail.Ticket.Version);
        detail = await p.TicketAsync(ids.Ticket); Assert.Equal(TicketStatus.Closed, detail.Ticket.Status); Assert.NotNull(detail.Ticket.ClosedAt); Assert.Equal(3, detail.Updates.Count);
        await Assert.ThrowsAsync<PortalException>(() => p.UpdateTicketAsync(ids.Ticket, new() { Body = "Después de cerrado" }, UpdateKind.Progress, detail.Ticket.Version));
        await p.UpdateTicketAsync(ids.Ticket, new() { Body = "Cambio adicional requerido" }, UpdateKind.Reopened, detail.Ticket.Version);
        Assert.Equal(TicketStatus.InProgress, (await p.TicketAsync(ids.Ticket)).Ticket.Status);
        Assert.Contains(await p.AuditAsync(), a => a.Action == "Cierre aprobado" && a.Resource == $"ticket:{ids.Ticket}");
    }
    [Fact] public async Task CrossClientAccessAndMutationsAreRejected()
    {
        var ids = await f.NewTicket(); using var scope = f.Services.CreateScope(); var p = scope.ServiceProvider.GetRequiredService<PortalService>();
        await f.Act("otro"); Assert.DoesNotContain((await p.TicketsAsync()).Rows, t => t.Id == ids.Ticket);
        await Assert.ThrowsAsync<PortalException>(() => p.TicketAsync(ids.Ticket)); await Assert.ThrowsAsync<PortalException>(() => p.CompanyAsync(ids.Company));
        Assert.Null(await p.LogoAsync(ids.Company));
        await Assert.ThrowsAsync<PortalException>(() => p.CreateTicketAsync(f.Input(ids.Project)));
        await Assert.ThrowsAsync<PortalException>(() => p.SaveCompanyAsync(new() { Name = "Prohibida" }, null));
        await Assert.ThrowsAsync<PortalException>(() => p.CreateUserAsync(new() { Email = "prohibido@test.invalid", FullName = "Prohibido", Password = "Temporal.Test123*" }));
        await Assert.ThrowsAsync<PortalException>(() => p.UsersAsync()); await Assert.ThrowsAsync<PortalException>(() => p.AuditAsync());
    }
    [Fact] public async Task LeaderCanOnlyCreateInAssignedProjects()
    {
        var ids = await f.NewTicket(); using var scope = f.Services.CreateScope(); var p = scope.ServiceProvider.GetRequiredService<PortalService>();
        await f.Act("lider"); Assert.Contains(await p.ProjectsAsync(), x => x.Id == ids.Project); Assert.NotEmpty(await p.UsersAsync(true));
        var second = await p.CreateTicketAsync(f.Input(ids.Project)); Assert.Equal(ids.Project, (await p.TicketAsync(second)).Ticket.ProjectId);
        var detail = await p.TicketAsync(ids.Ticket); await Assert.ThrowsAsync<PortalException>(() => p.UpdateTicketAsync(ids.Ticket, new() { Body = "Líder no responsable" }, UpdateKind.Progress, detail.Ticket.Version));
        await f.Act("lider2"); await Assert.ThrowsAsync<PortalException>(() => p.CreateTicketAsync(f.Input(ids.Project))); await Assert.ThrowsAsync<PortalException>(() => p.TicketAsync(ids.Ticket));
    }
    [Fact] public async Task StaleVersionCannotChangeTicketAndDuplicateClosureIsRejected()
    {
        var ids = await f.NewTicket(); using var scope = f.Services.CreateScope(); var p = scope.ServiceProvider.GetRequiredService<PortalService>(); await f.Act("consultor");
        var before = await p.TicketAsync(ids.Ticket); await p.UpdateTicketAsync(ids.Ticket, new() { Body = "Primer avance", Hours = 1 }, UpdateKind.Progress, before.Ticket.Version);
        await Assert.ThrowsAsync<PortalException>(() => p.UpdateTicketAsync(ids.Ticket, new() { Body = "Avance con versión antigua", Hours = 2 }, UpdateKind.Progress, before.Ticket.Version));
        var after = await p.TicketAsync(ids.Ticket); Assert.Single(after.Updates);
        await p.UpdateTicketAsync(ids.Ticket, new() { Body = "Cerrar" }, UpdateKind.ClosureRequest, after.Ticket.Version); after = await p.TicketAsync(ids.Ticket);
        await Assert.ThrowsAsync<PortalException>(() => p.UpdateTicketAsync(ids.Ticket, new() { Body = "Cerrar otra vez" }, UpdateKind.ClosureRequest, after.Ticket.Version));
        await f.Act("admin"); await p.UpdateTicketAsync(ids.Ticket, new() { Body = "Falta evidencia" }, UpdateKind.ClosureRejected, after.Ticket.Version); Assert.Equal(TicketStatus.InProgress, (await p.TicketAsync(ids.Ticket)).Ticket.Status);
    }
    [Fact] public async Task RolesAndInvalidHoursAreValidatedOnServer()
    {
        var ids = await f.NewTicket(); using var scope = f.Services.CreateScope(); var p = scope.ServiceProvider.GetRequiredService<PortalService>();
        var input = f.Input(ids.Project); input.ConsultantId = f.Users["auditor"]; await Assert.ThrowsAsync<PortalException>(() => p.CreateTicketAsync(input));
        input = f.Input(ids.Project); input.AllocatedHours = -1; await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => p.CreateTicketAsync(input));
        var detail = await p.TicketAsync(ids.Ticket); await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => p.UpdateTicketAsync(ids.Ticket, new() { Body = "Horas negativas", Hours = -1 }, UpdateKind.Progress, detail.Ticket.Version));
        Assert.Empty((await p.TicketAsync(ids.Ticket)).Updates);
    }
    [Fact] public async Task UsersAreCreatedWithHashedPasswordsAndDeletedAccessIsImmediate()
    {
        await f.Act("admin"); using var scope = f.Services.CreateScope(); var p = scope.ServiceProvider.GetRequiredService<PortalService>(); var email = Guid.NewGuid() + "@test.invalid";
        await p.CreateUserAsync(new() { Email = email, FullName = "Nuevo miembro", Role = Roles.Consultant, Password = "Temporal.Test123*" });
        var row = (await p.UsersAsync()).Single(x => x.Email == email); var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(); var u = await manager.FindByIdAsync(row.Id);
        Assert.NotEqual("Temporal.Test123*", u!.PasswordHash); Assert.True(u.MustChangePassword); Assert.True(await manager.CheckPasswordAsync(u, "Temporal.Test123*"));
        f.Services.GetRequiredService<TestAuth>().Principal = new(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, u.Id), new("AspNet.Identity.SecurityStamp", u.SecurityStamp!)], "test"));
        await Assert.ThrowsAsync<PortalException>(() => p.CurrentAsync());
        await f.Act("admin"); await p.SetUserActiveAsync(row.Id, false); Assert.False((await p.UsersAsync()).Single(x => x.Id == row.Id).Active);
        await Assert.ThrowsAsync<PortalException>(() => p.SetUserActiveAsync(f.Users["admin"], false));
        await p.SetUserActiveAsync(row.Id, true); Assert.True((await p.UsersAsync()).Single(x => x.Id == row.Id).Active);
        await p.ResetPasswordAsync(row.Id, "Reinicio.Test456*");
        using var fresh = f.Services.CreateScope(); var freshManager = fresh.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(); Assert.True(await freshManager.CheckPasswordAsync((await freshManager.FindByIdAsync(row.Id))!, "Reinicio.Test456*"));
    }
    [Fact] public async Task QueriesFiltersDashboardAndCompanyLogoWorkForEachRole()
    {
        var ids = await f.NewTicket(); using var scope = f.Services.CreateScope(); var p = scope.ServiceProvider.GetRequiredService<PortalService>();
        foreach (var name in new[] { "admin", "lider", "consultor", "auditor" }) {
            await f.Act(name); Assert.Contains(await p.CompaniesAsync(), c => c.Id == ids.Company); Assert.Contains(await p.ProjectsAsync(ids.Company), x => x.Id == ids.Project);
            Assert.Contains((await p.TicketsAsync("integración", TicketStatus.Open, ids.Project)).Rows, t => t.Id == ids.Ticket); Assert.True((await p.DashboardAsync()).Open > 0);
        }
        await f.Act("admin"); using var bitmap = new SKBitmap(24, 24); bitmap.Erase(SKColors.Teal); using var image = SKImage.FromBitmap(bitmap); using var png = image.Encode(SKEncodedImageFormat.Png, 100); var pixel = png.ToArray();
        await p.SaveCompanyAsync(new() { Name = "Con logo " + Guid.NewGuid() }, pixel, ids.Company); Assert.NotNull(await p.LogoAsync(ids.Company)); Assert.True((await p.CompanyAsync(ids.Company)).HasLogo);
    }
    [Fact] public void UnsafeAndOversizedImagesAreRejected()
    {
        Assert.Throws<PortalException>(() => PortalService.NormalizeImage(System.Text.Encoding.UTF8.GetBytes("<svg onload='alert(1)'></svg>")));
        Assert.Throws<PortalException>(() => PortalService.NormalizeImage(new byte[2 * 1024 * 1024 + 1]));
    }
    [Fact] public void UploadedImagesAreDecodedResizedAndNormalizedToPng()
    {
        using var bitmap = new SKBitmap(800, 400); bitmap.Erase(SKColors.Green); using var image = SKImage.FromBitmap(bitmap);
        foreach (var format in new[] { SKEncodedImageFormat.Png, SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Webp }) {
            using var encoded = image.Encode(format, 90); var result = PortalService.NormalizeImage(encoded.ToArray()); using var normalized = SKBitmap.Decode(result);
            Assert.Equal(320, normalized.Width); Assert.Equal(160, normalized.Height); Assert.Equal(new byte[] {137,80,78,71,13,10,26,10}, result.Take(8).ToArray());
        }
    }
    [Fact] public async Task BootstrapIsIdempotentAndDoesNotResetAdminPassword()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Bootstrap:AdminEmail"] = "bootstrap@test.invalid", ["Bootstrap:AdminPassword"] = "Inicial.Test123*" }).Build();
        using var scope = f.Services.CreateScope(); await Bootstrap.InitializeAsync(scope.ServiceProvider, config);
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(); var u = await manager.FindByEmailAsync("bootstrap@test.invalid");
        Assert.True(u!.MustChangePassword); Assert.True(await manager.IsInRoleAsync(u, Roles.Admin));
        Assert.True((await manager.ChangePasswordAsync(u, "Inicial.Test123*", "Cambiada.Test456*")).Succeeded);
        await Bootstrap.InitializeAsync(scope.ServiceProvider, config); Assert.True(await manager.CheckPasswordAsync(u, "Cambiada.Test456*"));
    }
}
