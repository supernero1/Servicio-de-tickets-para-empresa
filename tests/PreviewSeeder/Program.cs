using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Ticketera.Data;

var config = new ConfigurationBuilder().AddUserSecrets(typeof(ApplicationUser).Assembly, optional: true).AddEnvironmentVariables().Build();
var source = config.GetConnectionString("DefaultConnection") ?? Environment.GetEnvironmentVariable("TICKETERA_TEST_CONNECTION") ?? throw new InvalidOperationException("Configura una conexión de pruebas.");
var output = Path.GetFullPath("artifacts/preview.json"); Directory.CreateDirectory(Path.GetDirectoryName(output)!);
if (args.Contains("cleanup")) {
    if (!File.Exists(output)) return;
    var previous = JsonSerializer.Deserialize<PreviewInfo>(await File.ReadAllTextAsync(output))!;
    if (!System.Text.RegularExpressions.Regex.IsMatch(previous.Schema, "^preview_[a-f0-9]{32}$")) throw new InvalidOperationException("Esquema inválido.");
    await using var cleanup = new NpgsqlConnection(source); await cleanup.OpenAsync();
    await using var drop = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{previous.Schema}\" CASCADE", cleanup); await drop.ExecuteNonQueryAsync(); File.Delete(output); Console.WriteLine("Esquema de vista previa eliminado."); return;
}
if (File.Exists(output)) throw new InvalidOperationException("Limpia primero la vista previa anterior.");
var schema = "preview_" + Guid.NewGuid().ToString("N");
await using (var conn = new NpgsqlConnection(source)) { await conn.OpenAsync(); await using var create = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", conn); await create.ExecuteNonQueryAsync(); }
var connection = new NpgsqlConnectionStringBuilder(source) { SearchPath = schema }.ConnectionString;
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new PreviewInfo(schema, connection)));
var services = new ServiceCollection(); services.AddLogging(); services.AddDataProtection();
services.AddDbContext<ApplicationDbContext>(o => o.UseNpgsql(connection, n => n.MigrationsHistoryTable("__EFMigrationsHistory", schema)));
services.AddIdentityCore<ApplicationUser>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version3).AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>();
await using var provider = services.BuildServiceProvider(); await using var scope = provider.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(); await db.Database.MigrateAsync();
var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(); var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
foreach (var role in Roles.All) await roles.CreateAsync(new(role));
var users = new List<ApplicationUser>();
foreach (var pair in new[] { ("admin@preview.invalid", "Administrador de demostración", Roles.Admin), ("consultor@preview.invalid", "Camila Torres", Roles.Consultant), ("auditor@preview.invalid", "Diego Fuentes", Roles.Auditor), ("lider@preview.invalid", "Valentina Rojas", Roles.Leader) }) {
    var user = new ApplicationUser { UserName = pair.Item1, Email = pair.Item1, FullName = pair.Item2, EmailConfirmed = true };
    if (!(await manager.CreateAsync(user, config["Bootstrap:AdminPassword"] ?? "Temporal.Test123*")).Succeeded) throw new InvalidOperationException("Error creando usuario de prueba.");
    await manager.AddToRoleAsync(user, pair.Item3); users.Add(user);
}
var companies = new[] { new Company { Name = "Andes Retail", Description = "Transformación digital para una experiencia de compra conectada." }, new Company { Name = "Norte Energía", Description = "Tecnología que impulsa un futuro más sostenible." }, new Company { Name = "Grupo Horizonte", Description = "Conectamos procesos, personas y oportunidades." } }; db.Companies.AddRange(companies); await db.SaveChangesAsync();
var projects = new[] { new Project { CompanyId = companies[0].Id, Name = "Implementación ERP", Description = "Una gestión más clara para toda la operación.", LeaderId = users[3].Id }, new Project { CompanyId = companies[1].Id, Name = "Portal de operaciones", Description = "Los indicadores de la operación en tiempo real.", LeaderId = users[3].Id }, new Project { CompanyId = companies[2].Id, Name = "Integración de sistemas", Description = "Una fuente de información para el equipo.", LeaderId = users[3].Id } }; db.Projects.AddRange(projects); await db.SaveChangesAsync();
var titles = new[] { "Configurar módulo de facturación", "Validar integración de inventario", "Diseñar tablero de indicadores", "Revisar accesos del portal", "Conectar API de clientes", "Documentar flujo de aprobación" };
for (int i = 0; i < titles.Length; i++) {
    var t = new WorkTicket { ProjectId = projects[i % 3].Id, Title = titles[i], Description = "Revisar los requisitos, implementar la solución y documentar la evidencia de validación junto al equipo del cliente.", ConsultantId = users[1].Id, AuditorId = users[2].Id, CreatedById = users[0].Id, AllocatedHours = 8 + i * 2, Status = i == 1 ? TicketStatus.ClosureRequested : i == 5 ? TicketStatus.Closed : i % 2 == 0 ? TicketStatus.InProgress : TicketStatus.Open, Priority = i == 0 ? TicketPriority.High : TicketPriority.Normal, DueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)), UpdatedAt = DateTime.UtcNow.AddMinutes(-i * 15) };
    db.Tickets.Add(t); await db.SaveChangesAsync();
    db.TicketUpdates.Add(new() { TicketId = t.Id, AuthorId = users[1].Id, Body = "La configuración inicial está lista. Se adjunta el resumen del avance para revisión del equipo.", Hours = 3.5m + i, Kind = UpdateKind.Progress });
    if (t.Status == TicketStatus.ClosureRequested) db.TicketUpdates.Add(new() { TicketId = t.Id, AuthorId = users[2].Id, Body = "Validaciones completadas. Solicito el cierre del ticket.", Kind = UpdateKind.ClosureRequest });
}
await db.SaveChangesAsync(); Console.WriteLine("Vista previa preparada en un esquema temporal aislado.");
record PreviewInfo(string Schema, string Connection);
