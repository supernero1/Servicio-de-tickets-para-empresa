using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketera.Data;

namespace Ticketera.Tests;

public class BootstrapConfigurationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("correo-invalido")]
    public async Task MissingOrInvalidAdminEmailFailsBeforeAccessingDatabase(string? email)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Bootstrap:AdminEmail"] = email }).Build();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Bootstrap.InitializeAsync(services, config));

        Assert.Contains("Bootstrap:AdminEmail", error.Message);
    }
}
