using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
namespace Ticketera.Data;
public static class Bootstrap
{
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config)
    {
        var email = config["Bootstrap:AdminEmail"]?.Trim();
        if (string.IsNullOrWhiteSpace(email) || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            throw new InvalidOperationException("Configura Bootstrap:AdminEmail con un correo válido antes de inicializar.");
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var db = services.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        foreach (var role in Roles.All) if (!await roles.RoleExistsAsync(role)) Check(await roles.CreateAsync(new(role)));
        if (await users.FindByEmailAsync(email) == null)
        {
            var password = config["Bootstrap:AdminPassword"] ?? throw new InvalidOperationException("Configura Bootstrap:AdminPassword antes de inicializar.");
            var admin = new ApplicationUser { UserName = email, Email = email, FullName = "Administrador", EmailConfirmed = true, MustChangePassword = true };
            Check(await users.CreateAsync(admin, password)); Check(await users.AddToRoleAsync(admin, Roles.Admin));
            db.AuditEvents.Add(new() { ActorId = admin.Id, Action = "Administrador inicial creado", Resource = $"usuario:{admin.Id}" }); await db.SaveChangesAsync();
        }
        await tx.CommitAsync();
    }
    private static void Check(IdentityResult result) { if (!result.Succeeded) throw new InvalidOperationException("No se pudo inicializar Identity: " + string.Join(", ", result.Errors.Select(e => e.Code))); }
}
