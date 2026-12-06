using Main.Model;
using Main.Worker;
using Microsoft.AspNetCore.Builder;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddMainDatabase("maindb", disableRetry: true);

builder.AddMainWorkerBus();
builder.AddMainWorkerMetrics();

var app = builder.Build();
app.MapDefaultEndpoints();
app.Run();

/// <summary>Точка входа для хостинга в тестах.</summary>
public partial class Program;
