using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Ticketera.Data;
namespace Microsoft.AspNetCore.Routing;
internal static class IdentityComponentsEndpointRouteBuilderExtensions
{
    public static IEndpointConventionBuilder MapAdditionalIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        return endpoints.MapPost("/Account/Logout", async (HttpContext context, SignInManager<ApplicationUser> manager, IAntiforgery antiforgery) => {
            try { await antiforgery.ValidateRequestAsync(context); }
            catch (AntiforgeryValidationException) { return Results.BadRequest("Solicitud inválida. Recarga la página antes de cerrar sesión."); }
            await manager.SignOutAsync();
            return Results.LocalRedirect("/Account/Login");
        }).RequireAuthorization();
    }
}
