using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Persistence;
using APCS.Domain.Entities;
using APCS.Infrastructure.Persistence;
using APCS.Infrastructure.Persistence.Repositories;
using APCS.Infrastructure.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace APCS.Infrastructure.UnitTests.Persistence;

[TestClass]
public sealed class PersistenceRegistrationTests
{
    [TestMethod]
    [DataRow(null)]
    [DataRow("Host=replica1,replica2,primary;Database=apcs_tests;Username=test")]
    [DataRow("Host=localhost:15443,localhost:15444;Database=apcs_tests;Username=test;Target Session Attributes=prefer-standby")]
    public void AddInfrastructure_ReadContexts_InitializeProviderWithoutOpeningConnections(string? readConnection)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=apcs_tests;Username=test",
                ["ConnectionStrings:ReadReplicaUser"] = readConnection,
                ["ConnectionStrings:ReadReplicaAnalytics"] = readConnection,
                ["Jwt:SigningKey"] = new string('k', 32),
                ["Redis:ConnectionString"] = "localhost:6379",
                ["App:BaseUrl"] = "http://localhost:3000"
            }).Build();
        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var reads = scope.ServiceProvider.GetRequiredService<ReadOnlyAppDbContext>();
        var analytics = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        // This initializes the real EF/Npgsql provider, reproducing the original failure.
        reads.Database.GetDbConnection().Should().BeOfType<NpgsqlConnection>();
        analytics.Database.GetDbConnection().Should().BeOfType<NpgsqlConnection>();
        reads.Model.FindEntityType(typeof(User)).Should().NotBeNull();
        analytics.Model.FindEntityType(typeof(User)).Should().NotBeNull();
    }

    [TestMethod]
    public void AddInfrastructure_WithinOneScope_RegistersPersistenceAbstractions()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Host=localhost;Database=apcs_tests;Username=postgres;Password=postgres",
                ["Jwt:SigningKey"] = new string('k', 32),
                ["Redis:ConnectionString"] = "localhost:6379",
                ["App:BaseUrl"] = "http://localhost:3000"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var userRepository = scope.ServiceProvider.GetRequiredService<IRepository<User>>();
        var accountRepository = scope.ServiceProvider.GetRequiredService<IAccountRepository>();
        var accountService = scope.ServiceProvider.GetRequiredService<IAccountService>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();

        unitOfWork.Should().BeOfType<AppDbContext>();
        userRepository.Should().BeOfType<Repository<User>>();
        accountRepository.Should().BeOfType<AccountRepository>();
        accountService.Should().BeOfType<AccountService>();
        passwordHasher.Should().BeOfType<PasswordHasher<User>>();
    }
}
