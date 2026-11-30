using RutaRola.Api.Procesos;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RutaRola.Api.Errores;
using RutaRola.Api.Seguridad;
using RutaRola.Api.TiempoReal;
using RutaRola.Application.Operacion;
using RutaRola.Application;
using RutaRola.Application.Comun;
using RutaRola.Infrastructure;
using RutaRola.Infrastructure.Persistencia;

namespace RutaRola.Api.Configuracion;

public static class Servicios
{
    public const string PoliticaCors = "Frontend";

    public static WebApplicationBuilder AgregarServiciosApi(this WebApplicationBuilder builder)
    {
        var services = builder.Services;

        services.AgregarAplicacion();
        services.AgregarInfraestructura();
        services.AddHttpContextAccessor();
        services.AddScoped<ContextoUsuarioHttp>();
        services.AddScoped<IContextoUsuario>(sp => sp.GetRequiredService<ContextoUsuarioHttp>());
        services.AddSignalR().AddJsonProtocol(o => ConfigurarJson(o.PayloadSerializerOptions));
        services.AddSingleton<IAvisosRecorrido, AvisosRecorridoSignalR>();
        services.AddHostedService<ProcesoComunicacion>();
        services.AddOptions<RutaRola.Application.Soporte.OpcionesSoporte>()
            .Bind(builder.Configuration.GetSection(RutaRola.Application.Soporte.OpcionesSoporte.Seccion));
        services.AddOptions<RutaRola.Application.Suscripciones.OpcionesWompi>()
            .Bind(builder.Configuration.GetSection(RutaRola.Application.Suscripciones.OpcionesWompi.Seccion));
        services.AddOptions<RutaRola.Application.Comun.OpcionesCifrado>()
            .Bind(builder.Configuration.GetSection(RutaRola.Application.Comun.OpcionesCifrado.Seccion));
        services.AddOptions<RutaRola.Application.Comunicacion.OpcionesWhatsappMeta>()
            .Bind(builder.Configuration.GetSection(RutaRola.Application.Comunicacion.OpcionesWhatsappMeta.Seccion));
        services.AgregarSeguridad(builder.Configuration);

        services.AddControllers(o =>
            {
                o.Filters.Add<FiltroValidacion>();
                // Los campos obligatorios los valida FluentValidation (mensajes en español), no el model binding.
                o.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
            })
            .AddJsonOptions(o => ConfigurarJson(o.JsonSerializerOptions));
        services.ConfigureHttpJsonOptions(o => ConfigurarJson(o.SerializerOptions));
        services.AddRouting(o => o.LowercaseUrls = true);

        services.AddProblemDetails(o => o.CustomizeProblemDetails = DetallesProblema.Completar);
        services.AddExceptionHandler<ManejadorErrores>();

        services.AddCors(o => o.AddPolicy(PoliticaCors, politica => politica
            .WithOrigins(OrigenesCors(builder.Configuration))
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials())); // El cliente de SignalR negocia con credenciales.

        // Detrás del proxy del hosting: IP real del cliente (sesiones, auditoría) y esquema https.
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
        });

        services.AddHealthChecks().AddDbContextCheck<RutaRolaDbContext>("base_datos");

        services.AddOpenApi("v1", o => o.AddDocumentTransformer<DocumentoOpenApi>());

        return builder;
    }

    /// <summary>
    /// Enums en UPPER_SNAKE (<c>"EN_CURSO"</c>), propiedades en camelCase, fechas <c>YYYY-MM-DD</c>,
    /// horas <c>HH:mm</c>; igual que los tipos del frontend.
    /// </summary>
    public static void ConfigurarJson(JsonSerializerOptions opciones)
    {
        opciones.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        opciones.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper, allowIntegerValues: false));
        opciones.Converters.Add(new ConvertidorHora());
        opciones.Converters.Add(new ConvertidorFechaOpcional());
        opciones.Converters.Add(new ConvertidorHoraOpcional());
        opciones.Converters.Add(new ConvertidorIdOpcional());
    }

    /// <summary><c>Cors:Origenes</c> como lista (<c>Cors__Origenes__0</c>…) o como texto separado por comas.</summary>
    public static string[] OrigenesCors(IConfiguration configuracion)
    {
        var seccion = configuracion.GetSection("Cors:Origenes");
        var valores = seccion.Value is { } texto ? texto.Split(',') : seccion.Get<string[]>() ?? [];
        return valores.Select(o => o.Trim().TrimEnd('/')).Where(o => o.Length > 0).Distinct().ToArray();
    }

    public static WebApplication UsarPipelineApi(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseEncabezadosSeguridad(https: !app.Environment.IsDevelopment());
        // Antes del manejador de errores: registra el código que realmente recibe el cliente (404/409/422),
        // no un 500 por cada ErrorNegocio.
        app.UseSerilogRequestLoggingRutaRola();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseCors(PoliticaCors);
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.UseCambiosDatos();

        // Documentación (OpenAPI + Scalar): siempre fuera de producción; en producción solo con
        // Documentacion:Habilitada=true. Solo describe los endpoints: cada uno sigue exigiendo su token y permiso.
        if (!app.Environment.IsProduction() || app.Configuration.GetValue<bool>("Documentacion:Habilitada"))
        {
            app.MapOpenApi().AllowAnonymous();
            app.MapScalarApiReferenceRutaRola();
            app.MapGet("/", () => Results.Redirect("/docs")).ExcludeFromDescription().AllowAnonymous();
        }

        app.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResponseWriter = EscribirSalud,
            ResultStatusCodes =
            {
                [HealthStatus.Healthy] = StatusCodes.Status200OK,
                [HealthStatus.Degraded] = StatusCodes.Status200OK,
                [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
            },
        }).AllowAnonymous();
        app.MapControllers();
        app.MapHub<RecorridosHub>("/hubs/recorridos");
        return app;
    }

    private static Task EscribirSalud(HttpContext http, HealthReport reporte) =>
        http.Response.WriteAsJsonAsync(new
        {
            estado = reporte.Status.ToString(),
            duracionMs = (int)reporte.TotalDuration.TotalMilliseconds,
            componentes = reporte.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString()),
        });
}
