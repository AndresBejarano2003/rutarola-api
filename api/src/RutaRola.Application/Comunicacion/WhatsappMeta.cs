using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RutaRola.Application.Comun;
using RutaRola.Domain.Enums;

namespace RutaRola.Application.Comunicacion;

/// <summary>
/// Sección <c>Whatsapp:Meta</c> (WhatsApp Cloud API; secretos en variables de entorno, nunca en el repositorio) para
/// <c>Mensajeria:Whatsapp = Meta</c>. <see cref="IdTelefono"/> = "Identificador del número de teléfono" y
/// <see cref="IdCuenta"/> = "Identificador de la cuenta de WhatsApp Business" (WhatsApp Manager › Configuración de la
/// API); <see cref="Token"/> = token permanente de un usuario del sistema con <c>whatsapp_business_messaging</c> y
/// <c>whatsapp_business_management</c>; <see cref="SecretoApp"/> = clave secreta de la app (firma del webhook) y
/// <see cref="TokenVerificacion"/> = el texto que se escribe al registrar la URL del webhook.
/// </summary>
public class OpcionesWhatsappMeta
{
    public const string Seccion = "Whatsapp:Meta";

    public string IdTelefono { get; set; } = "";
    public string IdCuenta { get; set; } = "";
    public string Token { get; set; } = "";
    public string SecretoApp { get; set; } = "";
    public string TokenVerificacion { get; set; } = "";
    public string VersionApi { get; set; } = "v23.0";

    /// <summary>Lo que falta para enviar (null = completo).</summary>
    public string? Falta() =>
        IdTelefono.Length == 0 ? "Whatsapp:Meta:IdTelefono"
        : IdCuenta.Length == 0 ? "Whatsapp:Meta:IdCuenta"
        : Token.Length == 0 ? "Whatsapp:Meta:Token"
        : null;

    public string UrlApi => $"https://graph.facebook.com/{VersionApi}";
}

/// <summary>
/// Reglas puras de las plantillas de WhatsApp de Meta. RutaRola usa UN número para todas las empresas, así que las
/// plantillas las crea la plataforma en WhatsApp Manager con parámetros CON NOMBRE iguales a las variables de los
/// mensajes (<c>{{acudiente}}</c>, <c>{{mes}}</c>…, ver <see cref="Variables"/>) y la empresa elige cuál usar.
/// </summary>
public static partial class PlantillasWhatsapp
{
    /// <summary>Variables de <c>VARIABLES_MENSAJE</c> (sin llaves) que puede llevar una plantilla.</summary>
    public static readonly IReadOnlyList<string> Variables = ["empresa", "acudiente", "estudiante", "factura", "mes", "valor", "fecha_limite"];

    [GeneratedRegex(@"\{\{\s*([^{}\s]+)\s*\}\}")]
    private static partial Regex Marcador();

    /// <summary>Nombres de los parámetros de un texto de Meta, en orden y sin repetir.</summary>
    public static IReadOnlyList<string> Parametros(string texto) =>
        Marcador().Matches(texto).Select(m => m.Groups[1].Value).Distinct().ToList();

    /// <summary>Una plantilla de <c>GET /{waba}/message_templates</c>; null si no está aprobada.</summary>
    public static PlantillaWhatsappDto? Analizar(JsonElement plantilla)
    {
        if (Texto(plantilla, "status") != "APPROVED") return null;
        var cuerpo = "";
        var otrosConParametros = false;
        if (plantilla.TryGetProperty("components", out var componentes) && componentes.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in componentes.EnumerateArray())
            {
                var tipo = Texto(c, "type");
                var texto = Texto(c, "text");
                if (tipo == "BODY") cuerpo = texto;
                else if (Parametros(texto).Count > 0) otrosConParametros = true;
                if (c.TryGetProperty("buttons", out var botones) && botones.ValueKind == JsonValueKind.Array
                    && botones.EnumerateArray().Any(b => Parametros(Texto(b, "url")).Count > 0))
                {
                    otrosConParametros = true;
                }
            }
        }
        var parametros = Parametros(cuerpo);
        var desconocidos = parametros.Where(p => !Variables.Contains(p)).ToList();
        var motivo =
            parametros.Count > 0 && Texto(plantilla, "parameter_format") != "NAMED"
                ? "Usa parámetros numerados ({{1}}); créala con parámetros con nombre como {{acudiente}}."
            : desconocidos.Count > 0
                ? $"Tiene variables que RutaRola no conoce: {string.Join(", ", desconocidos.Select(d => "{{" + d + "}}"))}."
            : otrosConParametros
                ? "Tiene variables en el encabezado o en los botones; RutaRola solo llena las del cuerpo."
            : "";
        return new PlantillaWhatsappDto(
            Texto(plantilla, "name"), Texto(plantilla, "language"), Texto(plantilla, "category"), ATextoRutaRola(cuerpo), parametros,
            motivo.Length == 0, motivo);
    }

    /// <summary>Texto de la plantilla de Meta en el formato de RutaRola (<c>{{mes}}</c> → <c>{mes}</c>).</summary>
    public static string ATextoRutaRola(string texto) => Marcador().Replace(texto, m => "{" + m.Groups[1].Value + "}");

    /// <summary>
    /// Número para la API de Meta: solo dígitos con indicativo. Un celular colombiano de 10 dígitos (3xx…) recibe el 57;
    /// con <c>+</c> o indicativo se deja como está. null si no parece un número de WhatsApp.
    /// </summary>
    public static string? Telefono(string telefono)
    {
        var digitos = new string(telefono.Where(char.IsAsciiDigit).ToArray());
        if (digitos.StartsWith("00", StringComparison.Ordinal)) digitos = digitos[2..];
        if (digitos.Length == 10 && digitos[0] == '3' && !telefono.TrimStart().StartsWith('+')) digitos = "57" + digitos;
        return digitos.Length is >= 11 and <= 15 ? digitos : null;
    }

    /// <summary>Firma del webhook: <c>X-Hub-Signature-256: sha256=HMAC_SHA256(cuerpo, secreto de la app)</c>.</summary>
    public static bool FirmaValida(byte[] cuerpo, string? firma, string secretoApp)
    {
        if (secretoApp.Length == 0 || firma is null || !firma.StartsWith("sha256=", StringComparison.Ordinal)) return false;
        var esperada = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secretoApp), cuerpo));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(esperada), Encoding.ASCII.GetBytes(firma[7..].ToLowerInvariant()));
    }

    /// <summary>Estado de Meta (<c>sent</c>, <c>delivered</c>, <c>read</c>, <c>failed</c>) → estado del registro.</summary>
    public static EstadoMensaje? Estado(string estado) => estado switch
    {
        "sent" => EstadoMensaje.Enviado,
        "delivered" => EstadoMensaje.Entregado,
        "read" => EstadoMensaje.Leido,
        "failed" => EstadoMensaje.Fallido,
        _ => null,
    };

    /// <summary>Los estados avanzan (enviado → entregado → leído); fallido gana siempre. Meta puede mandarlos desordenados.</summary>
    public static bool Avanza(EstadoMensaje actual, EstadoMensaje nuevo) =>
        nuevo == EstadoMensaje.Fallido || (actual != EstadoMensaje.Fallido && nuevo > actual);

    /// <summary>Error de Meta en texto para el historial (sin datos del destinatario).</summary>
    public static string DetalleError(int codigo, string mensaje) => codigo switch
    {
        131026 => "El número no tiene WhatsApp o no pudo recibir el mensaje.",
        131047 => "Pasaron más de 24 horas desde el último mensaje del acudiente: solo se pueden enviar plantillas.",
        131049 => "Meta no entregó el mensaje para cuidar la experiencia del usuario (demasiados mensajes de marketing).",
        131050 => "El acudiente pidió no recibir mensajes de este número.",
        132000 or 132012 => "Los parámetros no coinciden con la plantilla de WhatsApp. Revísala en WhatsApp Manager.",
        132001 => "La plantilla no existe en ese idioma o aún no está aprobada.",
        131042 => "Hay un problema con el método de pago de la cuenta de WhatsApp Business.",
        190 => "El token de WhatsApp venció o no es válido.",
        _ => $"WhatsApp rechazó el mensaje ({codigo}): {mensaje}",
    };

    internal static string Texto(JsonElement e, string propiedad) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(propiedad, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}

/// <summary>
/// Webhook de WhatsApp (<c>/api/v1/whatsapp/eventos</c>): Meta avisa si cada mensaje se entregó, se leyó o falló, y
/// el registro de mensajes lo muestra. Busca por el id del mensaje (wamid) en modo sistema, porque el aviso no trae la
/// empresa; no guarda nada del texto que pueda llegar (respuestas de acudientes).
/// </summary>
public class ServicioEventosWhatsapp(IBaseDatos db, IOptions<OpcionesWhatsappMeta> opciones, TimeProvider reloj)
{
    /// <summary>Verificación de la URL (<c>hub.mode=subscribe</c>): devuelve el <c>hub.challenge</c> o null.</summary>
    public string? Verificar(string? modo, string? token, string? reto)
    {
        var esperado = opciones.Value.TokenVerificacion;
        return modo == "subscribe" && esperado.Length > 0 && token is not null
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(esperado))
            ? reto
            : null;
    }

    /// <summary>false = firma inválida (401). Los estados de mensajes que no son de RutaRola se ignoran.</summary>
    public async Task<bool> ProcesarAsync(byte[] cuerpo, string? firma, CancellationToken ct)
    {
        if (!PlantillasWhatsapp.FirmaValida(cuerpo, firma, opciones.Value.SecretoApp)) return false;
        using var documento = JsonDocument.Parse(cuerpo);
        var estados = new List<(string Id, EstadoMensaje Estado, string Detalle)>();
        foreach (var entrada in Arreglo(documento.RootElement, "entry"))
        {
            foreach (var cambio in Arreglo(entrada, "changes"))
            {
                if (!cambio.TryGetProperty("value", out var valor)) continue;
                foreach (var s in Arreglo(valor, "statuses"))
                {
                    if (PlantillasWhatsapp.Estado(PlantillasWhatsapp.Texto(s, "status")) is not { } estado) continue;
                    var error = Arreglo(s, "errors").FirstOrDefault();
                    var detalle = estado == EstadoMensaje.Fallido && error.ValueKind == JsonValueKind.Object
                        ? PlantillasWhatsapp.DetalleError(
                            error.TryGetProperty("code", out var c) && c.TryGetInt32(out var n) ? n : 0, PlantillasWhatsapp.Texto(error, "title"))
                        : "";
                    estados.Add((PlantillasWhatsapp.Texto(s, "id"), estado, detalle));
                }
            }
        }
        var ids = estados.Select(e => e.Id).Where(id => id.Length > 0).Distinct().ToList();
        if (ids.Count == 0) return true;

        db.UsarModoSistema();
        var mensajes = await db.MensajesWhatsapp.Where(m => m.IdExterno != null && ids.Contains(m.IdExterno)).ToListAsync(ct);
        foreach (var (id, estado, detalle) in estados)
        {
            foreach (var m in mensajes.Where(m => m.IdExterno == id && PlantillasWhatsapp.Avanza(m.Estado, estado)))
            {
                m.Estado = estado;
                if (detalle.Length > 0) m.Respuesta = detalle;
                else if (estado == EstadoMensaje.Entregado) m.Respuesta = "Entregado en el WhatsApp del acudiente.";
                else if (estado == EstadoMensaje.Leido) m.Respuesta = "El acudiente leyó el mensaje.";
                m.FechaEnvio ??= reloj.GetUtcNow().UtcDateTime;
            }
        }
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static IEnumerable<JsonElement> Arreglo(JsonElement e, string propiedad) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(propiedad, out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray()
            : [];
}
