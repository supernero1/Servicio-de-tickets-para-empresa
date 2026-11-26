using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using Ticketera.Services;
namespace Ticketera.Components;
public abstract class PortalPage : ComponentBase
{
    [Inject] protected PortalService Portal { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;
    [Inject] private ILogger<PortalPage> Logger { get; set; } = default!;
    protected Actor? Actor;
    protected string? Error, Success;
    protected bool Loading = true, Busy;
    protected async Task Load(Func<Task> action)
    {
        Loading = true; Error = null;
        try { Actor = await Portal.CurrentAsync(); await action(); }
        catch (Exception ex) { Report(ex); }
        finally { Loading = false; }
    }
    protected async Task Run(Func<Task> action, string? success = null)
    {
        if (Busy) return; Busy = true; Error = null; Success = null;
        try { await action(); Success = success; }
        catch (Exception ex) { Report(ex); }
        finally { Busy = false; }
    }
    private void Report(Exception ex)
    {
        Error = ex is PortalException or ValidationException ? ex.Message : "No pudimos completar la operación. Inténtalo nuevamente o contacta al administrador.";
        if (ex is not PortalException and not ValidationException) Logger.LogError(ex, "Error en una operación del portal");
    }
}
