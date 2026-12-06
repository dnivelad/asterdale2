using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using VisualIvr.Core.Flows;
using VisualIvr.Core.Sessions;
using VisualIvr.Server;
using VisualIvr.Server.Ari;
using VisualIvr.Server.Calls;
using VisualIvr.Server.Hubs;
using VisualIvr.Server.Prompts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<AriOptions>(builder.Configuration.GetSection("Ari"));
builder.Services.Configure<IvrOptions>(builder.Configuration.GetSection("Ivr"));
builder.Services.Configure<PromptOptions>(builder.Configuration.GetSection("Prompts"));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp => Flow.Load(RepoPaths.Resolve(sp.GetRequiredService<IOptions<IvrOptions>>().Value.FlowPath)));
builder.Services.AddSingleton(sp => new IvrEngine(sp.GetRequiredService<Flow>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddSingleton<AriEventQueue>();
builder.Services.AddSingleton<AriClient>();
builder.Services.AddSingleton<CallOrchestrator>();

// Order matters: prompts exist before Asterisk can hand us a call.
builder.Services.AddHostedService<PromptGenerator>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CallOrchestrator>());
builder.Services.AddHostedService<AriEventListener>();

builder.Services.AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase)));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase)));

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapHub<IvrHub>("/hub");
app.MapGet("/api/flow", (Flow flow) => flow);
if (app.Environment.IsDevelopment())
{
    // Lists live calls including their access codes: development only.
    app.MapGet("/api/sessions", (SessionStore store, Flow flow) => store.All().Select(s => SessionView.From(s, flow)));
}
app.MapGet("/healthz", () => "ok");

app.Run();
