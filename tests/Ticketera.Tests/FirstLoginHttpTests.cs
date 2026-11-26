using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ticketera.Data;

namespace Ticketera.Tests;

[Collection("PostgreSQL")]
public class FirstLoginHttpTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task TemporaryPasswordLoadsPublicAssetsAndStillBlocksProtectedPages()
    {
        using var scope = fixture.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = (await users.FindByIdAsync(fixture.Users["admin"]))!;
        admin.MustChangePassword = true;
        Assert.True((await users.UpdateAsync(admin)).Succeeded);
        try
        {
            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.UseSetting("ConnectionStrings:DefaultConnection", fixture.ScopedConnection);
                builder.UseSetting("Database:AutoMigrate", "false");
            });
            using var client = factory.CreateClient(new()
            {
                BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
            });
            var login = await client.GetStringAsync("/Account/Login");
            var fields = Tags(login, "input").Where(a => a.GetValueOrDefault("type") == "hidden")
                .ToDictionary(a => a["name"], a => a.GetValueOrDefault("value", ""));
            Assert.Contains("__RequestVerificationToken", fields.Keys);
            fields["Input.Email"] = admin.Email!;
            fields["Input.Password"] = "Temporal.Test123*";
            var signedIn = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(fields));
            Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
            Assert.Equal("/Account/ChangePassword", signedIn.Headers.Location?.OriginalString);

            var passwordPage = await client.GetStringAsync("/Account/ChangePassword");
            var styles = Tags(passwordPage, "link").Where(a => a.GetValueOrDefault("rel") == "stylesheet").ToList();
            Assert.True(styles.Count >= 2);
            foreach (var style in styles)
            {
                var response = await client.GetAsync(style["href"]);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
                Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            }
            var logo = Tags(passwordPage, "img").First(a => a.GetValueOrDefault("class") == "brand-image");
            var image = await client.GetAsync(logo["src"]);
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.Equal("image/svg+xml", image.Content.Headers.ContentType?.MediaType);

            foreach (var path in new[] { "/", "/empresas", "/tickets", "/usuarios" })
            {
                var blocked = await client.GetAsync(path);
                Assert.Equal(HttpStatusCode.Redirect, blocked.StatusCode);
                Assert.Equal("/Account/ChangePassword", blocked.Headers.Location?.OriginalString);
            }
        }
        finally
        {
            admin.MustChangePassword = false;
            Assert.True((await users.UpdateAsync(admin)).Succeeded);
        }
    }

    private static IEnumerable<Dictionary<string, string>> Tags(string html, string tag) =>
        Regex.Matches(html, $"<{tag}\\b[^>]*>", RegexOptions.IgnoreCase).Select(match =>
            Regex.Matches(match.Value, "([\\w-]+)=\"([^\"]*)\"").ToDictionary(
                a => a.Groups[1].Value, a => WebUtility.HtmlDecode(a.Groups[2].Value)));
}
