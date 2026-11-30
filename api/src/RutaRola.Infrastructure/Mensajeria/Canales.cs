using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using RutaRola.Application.Comunicacion;

namespace RutaRola.Infrastructure.Mensajeria;

/// <summary>
/// Modo de un canal (<c>Mensajeria:Whatsapp</c>, <c>Mensajeria:Correo</c>):
/// <c>Deshabilitado</c> (por defecto: no se envía ni se registra nada), <c>Simulado</c> (desarrollo:
/// registra el envío como entregado sin salir del servidor) y, solo para el correo, <c>Brevo</c> (API HTTPS
/// de Brevo, sirve en hostings que bloquean SMTP como el plan gratuito de Render) o <c>Smtp</c>; solo para
/// WhatsApp, <c>Meta</c> (WhatsApp Cloud API).
/// </summary>
public static class ModoCanal
{
    public const string Deshabilitado = "Deshabilitado";
    public const string Simulado = "Simulado";
    public const string Brevo = "Brevo";
    public const string Smtp = "Smtp";
    public const string Meta = "Meta";

    public static string Leer(IConfiguration configuracion, string canal, params string[] reales)
    {
        var valor = configuracion[$"Mensajeria:{canal}"];
        if (string.IsNullOrWhiteSpace(valor)) return Deshabilitado;
        var validos = new[] { Deshabilitado, Simulado }.Concat(reales).ToArray();
        return validos.FirstOrDefault(v => v.Equals(valor, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Mensajeria:{canal} = '{valor}' no es válido. Usa {string.Join(", ", validos.Select(v => $"'{v}'"))}.");
    }
}

/// <summary>
/// WhatsApp: deshabilitado, simulado (texto libre, no sale del servidor) o <c>Meta</c> (WhatsApp Cloud API con
/// <see cref="OpcionesWhatsappMeta"/>: solo plantillas aprobadas, con parámetros con nombre). Si falta la configuración
/// de Meta queda deshabilitado y lo dice en el log al arrancar. Nunca registra el texto ni el teléfono (datos de menores).
/// </summary>
internal sealed class CanalWhatsappServidor : ICanalWhatsapp, IDisposable
{
    private static readonly TimeSpan VigenciaPlantillas = TimeSpan.FromMinutes(5);

    private readonly ILogger<CanalWhatsappServidor> logger;
    private readonly OpcionesWhatsappMeta meta;
    private readonly string modo;
    private readonly HttpClient http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };
    private sealed record Cache(DateTime Hasta, PlantillasWhatsappDisponiblesDto Lista);
    private volatile Cache? cache;

    public CanalWhatsappServidor(IConfiguration configuracion, IOptions<OpcionesWhatsappMeta> opciones, ILogger<CanalWhatsappServidor> logger)
    {
        this.logger = logger;
        meta = opciones.Value;
        modo = ModoCanal.Leer(configuracion, "Whatsapp", ModoCanal.Meta);
        if (modo == ModoCanal.Meta && meta.Falta() is { } falta)
        {
            logger.LogError("WhatsApp Meta sin configurar ({Falta}): no se enviarán mensajes de WhatsApp", falta);
            modo = ModoCanal.Deshabilitado;
        }
    }

    public bool Habilitado => modo != ModoCanal.Deshabilitado;
    public bool UsaPlantillas => modo == ModoCanal.Meta;

    public async Task<ResultadoEnvio> EnviarAsync(MensajeSaliente mensaje, CancellationToken ct)
    {
        if (modo != ModoCanal.Meta)
        {
            logger.LogInformation("WhatsApp simulado: mensaje de {Caracteres} caracteres", mensaje.Texto.Length);
            return new ResultadoEnvio(true, "Entregado (simulado, sin proveedor configurado)", $"simulado-{Guid.CreateVersion7()}");
        }
        if (PlantillasWhatsapp.Telefono(mensaje.Telefono) is not { } numero)
        {
            return new ResultadoEnvio(false, "El teléfono del acudiente no es un celular válido para WhatsApp.");
        }
        var plantillas = await PlantillasAsync(ct);
        var plantilla = plantillas.Plantillas.FirstOrDefault(p => p.Nombre == mensaje.Plantilla && p.Idioma == mensaje.Idioma);
        // Sin la lista (Meta no respondió) se envían todas las variables; Meta rechaza si no coinciden.
        var nombres = plantilla?.Variables ?? (plantillas.Error.Length > 0 ? PlantillasWhatsapp.Variables : []);
        if (plantilla is null && plantillas.Error.Length == 0)
        {
            return new ResultadoEnvio(false, $"La plantilla de WhatsApp \"{mensaje.Plantilla}\" ya no está aprobada en Meta. Elige otra en la programación.");
        }
        var parametros = nombres.Select(n => new
        {
            type = "text",
            parameter_name = n,
            // Meta no acepta parámetros vacíos, saltos de línea ni más de 4 espacios seguidos.
            text = Limpiar(mensaje.Parametros.GetValueOrDefault(n) ?? ""),
        }).ToList();
        var cuerpo = new
        {
            messaging_product = "whatsapp",
            recipient_type = "individual",
            to = numero,
            type = "template",
            template = new
            {
                name = mensaje.Plantilla,
                language = new { code = mensaje.Idioma },
                components = parametros.Count == 0 ? [] : new object[] { new { type = "body", parameters = parametros } },
            },
        };
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, $"{meta.UrlApi}/{meta.IdTelefono}/messages")
        {
            Content = JsonContent.Create(cuerpo),
        };
        solicitud.Headers.Authorization = new AuthenticationHeaderValue("Bearer", meta.Token);
        using var respuesta = await http.SendAsync(solicitud, ct);
        using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct) is { Length: > 0 } t ? t : "{}");
        if (respuesta.IsSuccessStatusCode
            && json.RootElement.TryGetProperty("messages", out var mensajes) && mensajes.ValueKind == JsonValueKind.Array
            && mensajes.EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.Object } primero
            && primero.TryGetProperty("id", out var id))
        {
            return new ResultadoEnvio(true, "Enviado a WhatsApp.", id.GetString());
        }
        var (codigo, detalle) = ErrorMeta(json.RootElement);
        logger.LogWarning("WhatsApp Meta rechazó un mensaje: {Estado} código {Codigo}", (int)respuesta.StatusCode, codigo);
        return new ResultadoEnvio(false, PlantillasWhatsapp.DetalleError(codigo, detalle));
    }

    public async Task<PlantillasWhatsappDisponiblesDto> PlantillasAsync(CancellationToken ct)
    {
        if (modo != ModoCanal.Meta) return new(modo.ToUpperInvariant(), [], "");
        if (cache is { } c && c.Hasta > DateTime.UtcNow) return c.Lista;
        try
        {
            var lista = new List<PlantillaWhatsappDto>();
            string? url = $"{meta.UrlApi}/{meta.IdCuenta}/message_templates?fields=name,language,status,category,components,parameter_format&limit=100";
            for (var paginas = 0; url is not null && paginas < 10; paginas++)
            {
                using var solicitud = new HttpRequestMessage(HttpMethod.Get, url);
                solicitud.Headers.Authorization = new AuthenticationHeaderValue("Bearer", meta.Token);
                using var respuesta = await http.SendAsync(solicitud, ct);
                using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct));
                if (!respuesta.IsSuccessStatusCode)
                {
                    var (codigo, detalle) = ErrorMeta(json.RootElement);
                    logger.LogWarning("WhatsApp Meta no listó las plantillas: código {Codigo}", codigo);
                    return new("META", [], PlantillasWhatsapp.DetalleError(codigo, detalle));
                }
                if (json.RootElement.TryGetProperty("data", out var datos) && datos.ValueKind == JsonValueKind.Array)
                {
                    lista.AddRange(datos.EnumerateArray().Select(PlantillasWhatsapp.Analizar).OfType<PlantillaWhatsappDto>());
                }
                url = json.RootElement.TryGetProperty("paging", out var paginacion) && paginacion.TryGetProperty("next", out var siguiente)
                    ? siguiente.GetString()
                    : null;
            }
            var resultado = new PlantillasWhatsappDisponiblesDto("META", lista.OrderBy(p => p.Nombre).ThenBy(p => p.Idioma).ToList(), "");
            cache = new Cache(DateTime.UtcNow + VigenciaPlantillas, resultado);
            return resultado;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "WhatsApp Meta no respondió al listar las plantillas");
            return new("META", [], "WhatsApp (Meta) no respondió. Intenta de nuevo en unos minutos.");
        }
    }

    private static string Limpiar(string texto)
    {
        var limpio = Regex.Replace(texto.Replace('\n', ' ').Replace('\t', ' '), " {4,}", "   ").Trim();
        return limpio.Length == 0 ? "-" : limpio;
    }

    private static (int Codigo, string Detalle) ErrorMeta(JsonElement raiz) =>
        raiz.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object
            ? (e.TryGetProperty("code", out var c) && c.TryGetInt32(out var n) ? n : 0,
                e.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "")
            : (0, "sin respuesta");

    public void Dispose() => http.Dispose();
}

/// <summary>
/// Correo: deshabilitado, simulado, Brevo (<c>Correo:Brevo:ApiKey</c>) o SMTP (<c>Correo:Smtp:*</c>, STARTTLS en
/// el 587). Remitente: <c>Correo:Remitente</c> (verificado en el proveedor) y <c>Correo:NombreRemitente</c>.
/// Si falta la configuración del proveedor elegido, el canal queda deshabilitado y lo dice en el log al arrancar.
/// Nunca registra el destinatario ni el texto.
/// </summary>
internal sealed class CanalCorreoServidor : ICanalCorreo, IDisposable
{
    private const string UrlBrevo = "https://api.brevo.com/v3/smtp/email";

    private readonly IConfiguration configuracion;
    private readonly ILogger<CanalCorreoServidor> logger;
    private readonly string modo;
    private readonly string remitente;
    private readonly string nombreRemitente;
    /// <summary>Un solo cliente para toda la vida del proceso (el canal es singleton).</summary>
    private readonly HttpClient http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    public CanalCorreoServidor(IConfiguration configuracion, ILogger<CanalCorreoServidor> logger)
    {
        this.configuracion = configuracion;
        this.logger = logger;
        modo = ModoCanal.Leer(configuracion, "Correo", ModoCanal.Brevo, ModoCanal.Smtp);
        remitente = configuracion["Correo:Remitente"] ?? "";
        nombreRemitente = configuracion["Correo:NombreRemitente"] is { Length: > 0 } n ? n : "RutaRola";
        var falta = modo switch
        {
            ModoCanal.Brevo when string.IsNullOrWhiteSpace(configuracion["Correo:Brevo:ApiKey"]) => "Correo:Brevo:ApiKey",
            ModoCanal.Smtp when string.IsNullOrWhiteSpace(configuracion["Correo:Smtp:Servidor"]) => "Correo:Smtp:Servidor",
            ModoCanal.Brevo or ModoCanal.Smtp when string.IsNullOrWhiteSpace(remitente) => "Correo:Remitente",
            _ => null,
        };
        if (falta is not null)
        {
            logger.LogError("Correo {Modo} sin configurar ({Falta}): no se enviarán correos", modo, falta);
            modo = ModoCanal.Deshabilitado;
        }
        Habilitado = modo != ModoCanal.Deshabilitado;
    }

    public bool Habilitado { get; }

    public async Task<ResultadoEnvio> EnviarAsync(
        string destinatario, string asunto, string cuerpo, IReadOnlyList<AdjuntoCorreo> adjuntos, CancellationToken ct)
    {
        switch (modo)
        {
            case ModoCanal.Brevo:
                return await EnviarBrevoAsync(destinatario, asunto, cuerpo, adjuntos, ct);
            case ModoCanal.Smtp:
                return await EnviarSmtpAsync(destinatario, asunto, cuerpo, adjuntos, ct);
            default:
                logger.LogInformation("Correo simulado con {Adjuntos} adjunto(s)", adjuntos.Count);
                return new ResultadoEnvio(true, "Entregado (simulado, sin proveedor configurado)");
        }
    }

    private async Task<ResultadoEnvio> EnviarBrevoAsync(
        string destinatario, string asunto, string cuerpo, IReadOnlyList<AdjuntoCorreo> adjuntos, CancellationToken ct)
    {
        using var peticion = new HttpRequestMessage(HttpMethod.Post, UrlBrevo)
        {
            Content = System.Net.Http.Json.JsonContent.Create(new
            {
                sender = new { name = nombreRemitente, email = remitente },
                to = new[] { new { email = destinatario } },
                subject = asunto,
                textContent = cuerpo,
                attachment = adjuntos.Count == 0 ? null : adjuntos.Select(a => new { name = a.Nombre, content = Convert.ToBase64String(a.Contenido) }).ToArray(),
            }, options: new System.Text.Json.JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }),
        };
        peticion.Headers.Add("api-key", configuracion["Correo:Brevo:ApiKey"]);
        peticion.Headers.Accept.ParseAdd("application/json");
        using var respuesta = await http.SendAsync(peticion, ct);
        if (respuesta.IsSuccessStatusCode)
        {
            return new ResultadoEnvio(true, "Entregado a Brevo");
        }
        // El cuerpo de error de Brevo no trae el destinatario ni el texto.
        var detalle = await respuesta.Content.ReadAsStringAsync(ct);
        return new ResultadoEnvio(false, $"Brevo respondió {(int)respuesta.StatusCode}: {(detalle.Length > 300 ? detalle[..300] : detalle)}");
    }

    private async Task<ResultadoEnvio> EnviarSmtpAsync(
        string destinatario, string asunto, string cuerpo, IReadOnlyList<AdjuntoCorreo> adjuntos, CancellationToken ct)
    {
        using var mensaje = new System.Net.Mail.MailMessage
        {
            From = new System.Net.Mail.MailAddress(remitente, nombreRemitente),
            Subject = asunto,
            Body = cuerpo,
            IsBodyHtml = false,
        };
        mensaje.To.Add(destinatario);
        var flujos = new List<MemoryStream>();
        try
        {
            foreach (var a in adjuntos)
            {
                var flujo = new MemoryStream(a.Contenido);
                flujos.Add(flujo);
                mensaje.Attachments.Add(new System.Net.Mail.Attachment(flujo, a.Nombre, a.Tipo));
            }
            using var cliente = new System.Net.Mail.SmtpClient(configuracion["Correo:Smtp:Servidor"], configuracion.GetValue("Correo:Smtp:Puerto", 587))
            {
                EnableSsl = configuracion.GetValue("Correo:Smtp:Ssl", true),
                Credentials = string.IsNullOrEmpty(configuracion["Correo:Smtp:Usuario"])
                    ? null
                    : new System.Net.NetworkCredential(configuracion["Correo:Smtp:Usuario"], configuracion["Correo:Smtp:Clave"]),
                Timeout = 20_000,
            };
            await cliente.SendMailAsync(mensaje, ct);
            return new ResultadoEnvio(true, "Entregado al servidor SMTP");
        }
        catch (System.Net.Mail.SmtpException ex)
        {
            return new ResultadoEnvio(false, $"SMTP: {ex.StatusCode}");
        }
        finally
        {
            foreach (var f in flujos) f.Dispose();
        }
    }

    public void Dispose() => http.Dispose();
}
