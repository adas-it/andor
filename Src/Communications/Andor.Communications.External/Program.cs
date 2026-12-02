using Andor.Application.Common;
using Andor.Application.Communications.Interfaces;
using Andor.Communications.Application;
using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Infrastructure;
using Andor.Communications.Infrastructure.Context;
using Andor.Infrastructure.Communication.Gateway;
using Andor.ServiceDefaults;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

// This host is the delivery side of the queue, so it always dispatches in process.
builder.Services.AddOptions<NotificationOptions>()
    .Configure(o => o.DispatchMode = NotificationDispatchMode.InProcess);

builder.Services.TryAddSingleton(TimeProvider.System);

builder.Services.AddScoped<ISMTP, Smtp>();
builder.Services.AddScoped<ICommandsNotificationTypeRepository, CommandsNotificationTypeRepository>();
builder.Services.AddScoped<ICommandsNotificationRepository, CommandsNotificationRepository>();
builder.Services.AddScoped<ICommandsRecipientRepository, CommandsRecipientRepository>();
builder.Services.AddScoped<ICommandsMessageRepository, CommandsMessageRepository>();

builder.Services.TryAddSingleton<IPushProvider, NotConfiguredPushProvider>();
builder.Services.AddScoped<INotificationChannelSender, EmailChannelSender>();
builder.Services.AddScoped<INotificationChannelSender, PushChannelSender>();
builder.Services.AddScoped<INotificationChannelSender, InAppChannelSender>();

builder.Services.AddScoped<INotificationDispatcher, NotificationDispatcher>();
builder.Services.AddScoped<INotificationRequestService, NotificationRequestService>();
builder.Services.AddScoped<IRequestCommunicationService, RequestCommunicationService>();

await builder.Build().RunAsync();