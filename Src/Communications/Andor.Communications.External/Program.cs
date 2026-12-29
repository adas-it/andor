using Andor.Application.Common;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Infrastructure;
using Andor.Communications.Infrastructure.Context;
using Andor.ServiceDefaults;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.ConfigureFunctionsWebApplication();

builder.Services
    .AddApplicationInsightsTelemetryWorkerService()
    .ConfigureFunctionsApplicationInsights();

builder.Services.AddMemoryCache();

builder.Services.AddDbContext<CommunicationContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("Communication")));

builder.Services.AddOptions<ApplicationSettings>()
    .Bind(builder.Configuration.GetSection("ApplicationSettings"));

builder.Services.AddScoped<ICommandsNotificationTypeRepository, CommandsNotificationTypeRepository>();
builder.Services.AddScoped<ICommandsNotificationRepository, CommandsNotificationRepository>();
builder.Services.AddScoped<ICommandsRecipientRepository, CommandsRecipientRepository>();
builder.Services.AddScoped<ICommandsMessageRepository, CommandsMessageRepository>();
builder.Services.AddScoped<ICommandsPushDeviceRepository, CommandsPushDeviceRepository>();

builder.Services.AddNotificationDelivery();

await builder.Build().RunAsync();