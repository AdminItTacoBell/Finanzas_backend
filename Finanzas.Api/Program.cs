using System.Text;
using System.Security.Claims;
using Finanzas.Api.Controllers;
using Finanzas.Api.Health;
using Finanzas.Api.Jobs;
using Finanzas.Api.Middlewares;
using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Conciliacion;
using Finanzas.Infrastructure;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped(provider =>
{
    var contexto = provider.GetRequiredService<IHttpContextAccessor>().HttpContext;
    var id = contexto?.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? contexto?.User.FindFirstValue("sub");
    return new ContextoOperacion(int.TryParse(id, out var usuario) ? usuario : null,
        contexto?.Connection.RemoteIpAddress?.ToString(), contexto?.TraceIdentifier);
});
builder.Services.AddFinanceInfrastructure();
builder.Services.Configure<ConciliacionPreparacionOptions>(builder.Configuration.GetSection(ConciliacionPreparacionOptions.SectionName));
if (builder.Configuration.GetValue<bool>("ConciliacionVentas:ProcesarEnFinanzas"))
    builder.Services.AddHostedService<ConciliacionJob>();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()?
    .Where(value => !string.IsNullOrWhiteSpace(value))
    .Select(value => value.Trim().TrimEnd('/'))
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray() ?? [];

if (!builder.Environment.IsDevelopment() && allowedOrigins.Length == 0)
{
    throw new InvalidOperationException("Configura Cors__AllowedOrigins__0 fuera de Development.");
}

builder.Services.AddCors(options => options.AddPolicy("FinanceFrontend", policy => policy
    .WithOrigins(allowedOrigins)
    .WithExposedHeaders("Content-Disposition", "X-Request-Id")
    .AllowAnyHeader()
    .AllowAnyMethod()));

var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.Issuer)
    || string.IsNullOrWhiteSpace(jwt.Audience)
    || string.IsNullOrWhiteSpace(jwt.Key))
{
    throw new InvalidOperationException("Configura Jwt__Issuer, Jwt__Audience y Jwt__Key.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options => options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
        ClockSkew = TimeSpan.Zero
    })
    .AddScheme<AuthenticationSchemeOptions, InternalApiKeyAuthenticationHandler>(
        InternalApiKeyAuthenticationHandler.SchemeName, _ => { });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    foreach (var permiso in new[]
    {
        FacturasPosController.PermisoVer,
        FacturasPosController.PermisoDetalle,
        FacturasPosController.PermisoPagos,
        ReportesVentasController.PermisoDepositos,
        ReportesVentasController.PermisoTotales,
        ReportesVentasController.PermisoEfectivo,
        ReportesVentasController.PermisoTarjeta,
        ReportesVentasController.PermisoConsolidado,
        ReportesVentasController.PermisoVoucher,
        SincronizacionInventarioController.PermisoVer,
        SincronizacionInventarioController.PermisoReparar,
        ReportesSobresController.PermisoSobres,
        DashboardVentasController.PermisoDashboard,
        LibrosVentasController.PermisoVer,
        LibrosVentasController.PermisoLibroCompras,
        NotasCreditoController.Ver,
        NotasCreditoController.Crear,
        NotasCreditoController.Editar,
        NotasCreditoController.Estado,
        CuentasContablesConsultaController.Ver,
        CuentasContablesConsultaController.Crear,
        CuentasContablesConsultaController.Editar,
        CuentasContablesConsultaController.Estado,
        CuentasBancariasController.Ver,
        CuentasBancariasController.Reintegros,
        SalidasLoteController.PendientesCaja,
        SalidasLoteController.SalidasOficina,
        AuditoriaFinancieraController.Ver,
        AuditoriaFinancieraController.ExportarPermiso,
        IntegracionContableController.Ver,
        IntegracionContableController.Crear,
        IntegracionContableController.Editar,
        IntegracionContableController.Estado,
        FacturasSatLiquidacionesController.PermisoVer,
        FacturaSatBusquedaController.CrearCajaChica,
        CapturaCajaChicaController.RegistrarRecibo,
        FacturaSatBusquedaController.CrearOficina,
        CapturaViaticosOficinaController.RegistrarRecibo,
        FacturaSatBusquedaController.CrearBodega,
        CapturaViaticosBodegaController.RegistrarRecibo,
        MisLiquidacionesController.Permiso,
        ListadosLiquidacionesController.CajaGerencia,
        ListadosLiquidacionesController.CajaFinanzas,
        ListadosLiquidacionesController.OficinaPropias,
        ListadosLiquidacionesController.OficinaGerencia,
        ListadosLiquidacionesController.OficinaFinanzas,
        ListadosLiquidacionesController.BodegaPropias,
        ListadosLiquidacionesController.BodegaGerencia,
        ListadosLiquidacionesController.BodegaFinanzas,
        ListadosLiquidacionesController.BodegaCierres,
        ChequesController.Ver,
        ChequesController.Crear,
        ChequesController.Editar,
        ChequesController.CorregirPeriodo,
        ChequesController.ValidarCierres,
        ChequesController.AprobarCierre,
        ChequesController.RechazarCierre,
        ChequesController.VerReportes,
        ConciliacionConsultasController.PermisoVer,
        ConciliacionConsultasController.PermisoImportar,
        ConciliacionConsultasController.PermisoResolver,
        ConciliacionConsultasController.PermisoAnular,
        ConciliacionConsultasController.PermisoConciliar,
        ConciliacionConsultasController.PermisoExportar,
    })
        options.AddPolicy(permiso, policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permiso)));
    options.AddPolicy(CuentasContablesConsultaController.SeleccionarReferencias, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(CuentasContablesConsultaController.Ver, CuentasContablesConsultaController.Crear,
            CuentasContablesConsultaController.Editar)));
    options.AddPolicy(SalidasLoteController.AmbosPermisosCaja, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(SalidasLoteController.PendientesCaja, SalidasLoteController.LotesGeneradosCaja)));
    options.AddPolicy(ChequesController.SeleccionarContexto, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(ChequesController.Ver, ChequesController.Crear,
            ChequesController.Editar)));
    options.AddPolicy(ExportacionesChequeBodegaController.Descargar, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(ChequesController.VerReportes, ChequesController.ValidarCierres,
            ChequesController.AprobarCierre, ChequesController.RechazarCierre)));
    options.AddPolicy(SalidasLoteController.AprobarReposicionCaja, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(SalidasLoteController.PendientesCaja, ListadosLiquidacionesController.CajaFinanzas)));
    options.AddPolicy(ListadosLiquidacionesController.VerContextoOficina, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement("finanzas.liquidaciones.viaticos-oficina.ver", ListadosLiquidacionesController.OficinaPropias,
            FacturaSatBusquedaController.CrearOficina, ListadosLiquidacionesController.OficinaGerencia, ListadosLiquidacionesController.OficinaFinanzas)));
    options.AddPolicy(RevisionViaticosOficinaController.RevisarDetalle, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(ListadosLiquidacionesController.OficinaGerencia, ListadosLiquidacionesController.OficinaFinanzas)));
    options.AddPolicy(CapturaViaticosBodegaController.VerContexto, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement("finanzas.liquidaciones.viaticos-bodega.ver", ListadosLiquidacionesController.BodegaPropias,
            FacturaSatBusquedaController.CrearBodega, ListadosLiquidacionesController.BodegaCierres)));
    options.AddPolicy(CapturaViaticosBodegaController.VerCheques, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(ListadosLiquidacionesController.BodegaPropias, FacturaSatBusquedaController.CrearBodega)));
    options.AddPolicy(CapturaCajaChicaController.VerContexto, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement("finanzas.liquidaciones.caja-chica-restaurante.ver",
            "finanzas.liquidaciones.caja-chica-restaurante.mis-liquidaciones", FacturaSatBusquedaController.CrearCajaChica,
            ListadosLiquidacionesController.CajaGerencia, ListadosLiquidacionesController.CajaFinanzas)));
    options.AddPolicy(RevisionCajaChicaController.RevisarDetalle, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(ListadosLiquidacionesController.CajaGerencia, ListadosLiquidacionesController.CajaFinanzas)));
    const string verReportes = ReportesParcialesBodegaController.VerReportes;
    var permisosConsultaParciales = new[] { verReportes, verReportes + ".ver" }.Concat(ReportesParcialesBodegaController.PermisosRevision);
    options.AddPolicy(ReportesParcialesBodegaController.ConsultaGlobal, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(permisosConsultaParciales.ToArray())));
    options.AddPolicy(ReportesParcialesBodegaController.Ver, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement([.. permisosConsultaParciales,
            .. ReportesParcialesBodegaController.PermisosOperador, ListadosLiquidacionesController.BodegaPropias])));
    options.AddPolicy(ReportesParcialesBodegaController.Operador, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(ReportesParcialesBodegaController.PermisosOperador)));
    options.AddPolicy(ReportesParcialesBodegaController.ExportacionGlobal, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement([verReportes, verReportes + ".descargar", .. ReportesParcialesBodegaController.PermisosRevision])));
    options.AddPolicy(MisLiquidacionesController.VerExpediente, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(MisLiquidacionesController.Permiso, FacturaSatBusquedaController.CrearCajaChica,
            ListadosLiquidacionesController.CajaGerencia, ListadosLiquidacionesController.CajaFinanzas,
            "finanzas.liquidaciones.caja-chica-restaurante.ver")));
    options.AddPolicy(ListadosLiquidacionesController.OficinaExpediente, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(ListadosLiquidacionesController.OficinaPropias,
            ListadosLiquidacionesController.OficinaGerencia, ListadosLiquidacionesController.OficinaFinanzas,
            FacturaSatBusquedaController.CrearOficina, "finanzas.liquidaciones.viaticos-oficina.ver")));
    options.AddPolicy(ListadosLiquidacionesController.BodegaExpediente, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(ListadosLiquidacionesController.BodegaGerencia,
            ListadosLiquidacionesController.BodegaFinanzas)));
    options.AddPolicy(DashboardVentasController.PermisoUltimaFecha, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(
            ReportesVentasController.PermisoDepositos, ReportesVentasController.PermisoTotales,
            ReportesVentasController.PermisoEfectivo, ReportesVentasController.PermisoTarjeta,
            ReportesVentasController.PermisoConsolidado, ReportesVentasController.PermisoVoucher,
            LibrosVentasController.PermisoVer)));
});
builder.Services.AddScoped<IAuthorizationHandler, ErpPermissionAuthorizationHandler>();
builder.Services.AddScoped<ErpRestaurantesAutorizados>();

var erpBaseUrl = builder.Configuration["Erp:BaseUrl"]?.Trim().TrimEnd('/');
var validErpUrl = Uri.TryCreate(
    string.IsNullOrWhiteSpace(erpBaseUrl) ? null : $"{erpBaseUrl}/",
    UriKind.Absolute,
    out var erpBaseUri);
var internalApiKey = builder.Configuration["Erp:InternalApiKey"];
var internalApiKeyHeader = builder.Configuration["Erp:InternalApiKeyHeader"] ?? "X-Internal-Api-Key";

builder.Services.AddHttpClient(ErpHttpClientNames.Permissions, client =>
{
    if (validErpUrl) client.BaseAddress = erpBaseUri;
    client.Timeout = Timeout.InfiniteTimeSpan;
}).AddStandardResilienceHandler(ConfigureErpResilience);
builder.Services.AddHttpClient(ErpHttpClientNames.InternalCatalogs, client =>
{
    ConfigurarClienteInterno(client);
    client.Timeout = Timeout.InfiniteTimeSpan;
}).AddStandardResilienceHandler(ConfigureErpResilience);
builder.Services.AddHttpClient(ErpHttpClientNames.InternalNotifications, client =>
{
    ConfigurarClienteInterno(client);
    client.Timeout = TimeSpan.FromSeconds(15);
});

void ConfigurarClienteInterno(HttpClient client)
{
    if (validErpUrl) client.BaseAddress = erpBaseUri;
    if (!string.IsNullOrWhiteSpace(internalApiKey))
    {
        client.DefaultRequestHeaders.TryAddWithoutValidation(internalApiKeyHeader, internalApiKey);
    }
}

builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<FinanceDatabaseHealthCheck>("finance-db", tags: ["ready"]);

builder.Services.AddSwaggerGen(options =>
{
    options.CustomSchemaIds(SchemaId);
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme
        {
            Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
        }] = []
    });
});

static string SchemaId(Type tipo) => tipo.IsGenericType
    ? string.Concat(tipo.GetGenericArguments().Select(SchemaId)) + tipo.Name.Split('`')[0]
    : tipo.IsNested ? tipo.DeclaringType!.Name + tipo.Name : tipo.Name.Replace("[]", "Array");

var app = builder.Build();

if (!validErpUrl)
{
    app.Logger.LogWarning("Erp__BaseUrl no esta configurada; permisos y catalogos externos fallaran de forma cerrada.");
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseForwardedHeaders();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<ExceptionMiddleware>();
app.UseWhen(context => !context.Request.Path.StartsWithSegments("/health"),
    branch => branch.UseHttpsRedirection());
app.UseCors("FinanceFrontend");
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("live")
}).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
}).AllowAnonymous();
app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("live")
}).AllowAnonymous();
app.MapControllers();

static void ConfigureErpResilience(HttpStandardResilienceOptions options)
{
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(8);
    options.Retry.MaxRetryAttempts = 2;
    options.CircuitBreaker.FailureRatio = 0.5;
    options.CircuitBreaker.MinimumThroughput = 10;
    options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(30);
    options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(30);
}

app.Run();

public partial class Program;
