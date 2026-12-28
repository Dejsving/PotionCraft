using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;
using PotionCraft.Server.Controllers;
using PotionCraft.Server.Services.Identity;
using PotionCraft.Tests.Infrastructure;

namespace PotionCraft.Tests.Api;

/// <summary>Проверяет одновременное применение кода независимыми соединениями SQLite.</summary>
public sealed class InvitationConcurrencyTests
{
    /// <summary>Проверяет, что один код не назначает Мастера двум игрокам.</summary>
    [Fact]
    public async Task AcceptInvitation_ConcurrentRequestsAssignOnlyOnePlayer()
    {
        var path = Path.Combine(Path.GetTempPath(), $"potioncraft-invitation-{Guid.NewGuid():N}.db");
        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Pooling = false,
                DefaultTimeout = 30
            }.ToString();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDataProtection();
            services.AddHttpContextAccessor();
            services.AddDbContext<PotionCraftDbContext>(options => options.UseSqlite(connectionString));
            services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(IdentityConfiguration.ConfigureIdentityOptions)
                .AddEntityFrameworkStores<PotionCraftDbContext>();
            await using var provider = services.BuildServiceProvider();

            Guid firstId;
            Guid secondId;
            string code;
            await using (var scope = provider.CreateAsyncScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<PotionCraftDbContext>();
                await context.Database.EnsureCreatedAsync();
                var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
                Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(UserRoles.Master))).Succeeded);
                Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(UserRoles.Player))).Succeeded);
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var master = await CreateUserAsync(users, "master", UserRoles.Master);
                firstId = (await CreateUserAsync(users, "first", UserRoles.Player)).Id;
                secondId = (await CreateUserAsync(users, "second", UserRoles.Player)).Id;
                var result = Assert.IsType<OkObjectResult>(await CreateController(scope.ServiceProvider, master.Id, UserRoles.Master).CreateInvitation());
                code = Assert.IsType<MasterInvitationResponse>(result.Value).Code;
            }

            using var start = new ManualResetEventSlim();
            using var ready = new CountdownEvent(2);
            async Task<IActionResult> AcceptAsync(Guid playerId)
            {
                await using var scope = provider.CreateAsyncScope();
                ready.Signal();
                start.Wait();
                return await CreateController(scope.ServiceProvider, playerId, UserRoles.Player)
                    .AcceptInvitation(new AcceptInvitationRequest(code, null));
            }

            var first = Task.Run(() => AcceptAsync(firstId));
            var second = Task.Run(() => AcceptAsync(secondId));
            var bothReady = ready.Wait(TimeSpan.FromSeconds(10));
            start.Set();
            var results = await Task.WhenAll(first, second);

            Assert.True(bothReady, "Оба запроса должны начать выполнение одновременно.");
            Assert.Single(results.OfType<OkObjectResult>());
            Assert.Single(results.OfType<BadRequestObjectResult>());
            await using var checkScope = provider.CreateAsyncScope();
            var db = checkScope.ServiceProvider.GetRequiredService<PotionCraftDbContext>();
            Assert.Equal(1, await db.Users.CountAsync(user => user.MasterId != null));
            Assert.True((await db.MasterInvitations.SingleAsync()).IsUsed);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + "-wal");
            File.Delete(path + "-shm");
        }
    }

    /// <summary>Создаёт подтверждённую тестовую учётную запись с одной ролью.</summary>
    private static async Task<ApplicationUser> CreateUserAsync(UserManager<ApplicationUser> users, string name, string role)
    {
        var user = new ApplicationUser { UserName = name, Email = $"{name}@example.test", EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, "password123")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    /// <summary>Создаёт контроллер от имени тестового пользователя.</summary>
    private static AccountController CreateController(IServiceProvider services, Guid userId, string role)
    {
        var http = new DefaultHttpContext
        {
            RequestServices = services,
            User = IdentityTestHost.CreatePrincipal(userId, role)
        };
        services.GetRequiredService<IHttpContextAccessor>().HttpContext = http;
        return new AccountController(
            services.GetRequiredService<UserManager<ApplicationUser>>(),
            services.GetRequiredService<SignInManager<ApplicationUser>>(),
            services.GetRequiredService<PotionCraftDbContext>(),
            TimeProvider.System)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
    }
}
