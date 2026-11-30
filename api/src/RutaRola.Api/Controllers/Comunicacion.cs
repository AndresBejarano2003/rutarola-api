using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RutaRola.Api.Seguridad;
using RutaRola.Application.Comun;
using RutaRola.Application.Comunicacion;
using RutaRola.Domain.Seguridad;

namespace RutaRola.Api.Controllers;

/// <summary>Bandeja del usuario autenticado (<c>inicio/notificaciones/notificaciones-http.ts</c>). Las crea el servidor.</summary>
[RequierePermiso(Permisos.NotificacionesPropias)]
public class NotificacionesController(ServicioNotificaciones servicio) : ControladorApi
{
    [HttpGet]
    public Task<ListaPaginada<NotificacionDto>> Listar([FromQuery] FiltrosNotificacion filtros, [FromQuery] Paginacion paginacion, CancellationToken ct) =>
        servicio.ListarAsync(filtros, paginacion, ct);

    [HttpGet("resumen")]
    public Task<ResumenNotificacionesDto> Resumen(CancellationToken ct) => servicio.ResumenAsync(ct);

    [HttpPatch("lectura")]
    public async Task<IActionResult> MarcarLeidas(SolicitudLectura solicitud, CancellationToken ct)
    {
        await servicio.MarcarLeidasAsync(solicitud, ct);
        return NoContent();
    }

    [HttpPost("leer-todas")]
    public async Task<IActionResult> LeerTodas(CancellationToken ct)
    {
        await servicio.MarcarTodasLeidasAsync(ct);
        return NoContent();
    }

    [HttpPatch("archivo")]
    public async Task<IActionResult> Archivar(SolicitudArchivo solicitud, CancellationToken ct)
    {
        await servicio.ArchivarAsync(solicitud, ct);
        return NoContent();
    }

    [HttpPost("eliminar")]
    public async Task<IActionResult> Eliminar(SolicitudIds solicitud, CancellationToken ct)
    {
        await servicio.EliminarAsync(solicitud, ct);
        return NoContent();
    }

    /// <summary><c>bandeja</c> ENTRADA | ARCHIVADAS: elimina todas las de esa bandeja.</summary>
    [HttpDelete]
    public async Task<IActionResult> Vaciar([FromQuery] string? bandeja, CancellationToken ct)
    {
        await servicio.VaciarAsync(bandeja, ct);
        return NoContent();
    }
}

/// <summary>Portal del acudiente del token (<c>portal/portal-http.ts</c>), solo lectura.</summary>
[RequierePermiso(Permisos.PortalConsultar)]
public class PortalController(ServicioPortal servicio) : ControladorApi
{
    [HttpGet]
    public Task<PortalAcudienteDto> Obtener(CancellationToken ct) => servicio.ObtenerAsync(ct);

    /// <summary>Avisos de ausencia de hoy en adelante de los estudiantes del acudiente del token.</summary>
    [HttpGet("avisos")]
    public Task<IReadOnlyList<RutaRola.Application.Operacion.AvisoAusenciaDto>> Avisos(
        [FromServices] RutaRola.Application.Operacion.ServicioAvisosAusencia avisos, CancellationToken ct) => avisos.DelAcudienteAsync(ct);

    /// <summary>El acudiente avisa que su estudiante no viaja (hoy a 30 días). 409 si ya hay aviso ese día; 422 si el trayecto ya terminó.</summary>
    [HttpPost("avisos")]
    [ProducesResponseType<RutaRola.Application.Operacion.AvisoAusenciaDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CrearAviso(
        RutaRola.Application.Operacion.SolicitudAvisoAusencia solicitud, [FromServices] RutaRola.Application.Operacion.ServicioAvisosAusencia avisos,
        CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await avisos.CrearAsync(solicitud, ct));

    /// <summary>
    /// Pago en línea: meses con saldo de una factura del acudiente → URL del checkout de Wompi de SU empresa. 422 si la
    /// empresa no tiene pagos en línea activos o un mes no tiene saldo.
    /// </summary>
    [HttpPost("pagos")]
    [RequiereFuncionPlan(RutaRola.Application.Suscripciones.FuncionPlan.PagosEnLinea)]
    public Task<RutaRola.Application.Finanzas.CheckoutPagoEnLineaDto> Pagar(
        RutaRola.Application.Finanzas.SolicitudPagoEnLinea solicitud, [FromServices] RutaRola.Application.Finanzas.ServicioPagosEnLinea pagos,
        CancellationToken ct) => pagos.CrearPagoAsync(solicitud, ct);

    /// <summary>Al volver de Wompi (<c>?pago=&amp;id=</c>): consulta la transacción y, si quedó aprobada, crea el recibo.</summary>
    [HttpPost("pagos/{referencia}/verificacion")]
    public Task<RutaRola.Application.Finanzas.PagoEnLineaDto> VerificarPago(
        string referencia, RutaRola.Application.Suscripciones.SolicitudVerificacionPago solicitud,
        [FromServices] RutaRola.Application.Finanzas.ServicioPagosEnLinea pagos, CancellationToken ct) =>
        pagos.VerificarAsync(referencia, solicitud, ct);

    /// <summary>Retira el aviso (422 si la ruta ya lo confirmó o es de un día pasado).</summary>
    [HttpDelete("avisos/{id:guid}")]
    public async Task<IActionResult> CancelarAviso(Guid id, [FromServices] RutaRola.Application.Operacion.ServicioAvisosAusencia avisos, CancellationToken ct)
    {
        await avisos.CancelarAsync(id, ct);
        return NoContent();
    }
}

/// <summary>Registro de los mensajes de WhatsApp que envió el servidor (solo lectura).</summary>
[Route("api/v1/mensajes-whatsapp")]
[RequierePermiso(Permisos.MensajesLeer)]
public class MensajesWhatsappController(ServicioMensajesWhatsapp servicio) : ControladorApi
{
    [HttpGet]
    public Task<ListaPaginada<MensajeWhatsappDto>> Listar(
        [FromQuery] FiltrosMensajeWhatsapp filtros, [FromQuery] Paginacion paginacion, CancellationToken ct) =>
        servicio.ListarAsync(filtros, paginacion, ct);
}

/// <summary>
/// Plantillas aprobadas en WhatsApp Manager para elegir el mensaje de WhatsApp de una programación
/// (<c>finanzas/programacion/plantillas-whatsapp-http.ts</c>). <c>modo</c> META = solo plantillas; SIMULADO/DESHABILITADO = texto libre.
/// </summary>
[Route("api/v1/whatsapp")]
public class WhatsappController(ICanalWhatsapp canal, ServicioEventosWhatsapp eventos) : ControladorApi
{
    [HttpGet("plantillas")]
    [RequierePermiso(Permisos.ProgramacionesLeer)]
    public Task<PlantillasWhatsappDisponiblesDto> Plantillas(CancellationToken ct) => canal.PlantillasAsync(ct);

    /// <summary>Verificación de la URL del webhook en la app de Meta (WhatsApp › Configuración): responde el <c>hub.challenge</c>.</summary>
    [HttpGet("eventos")]
    [AllowAnonymous]
    public IActionResult Verificar(
        [FromQuery(Name = "hub.mode")] string? modo, [FromQuery(Name = "hub.verify_token")] string? token,
        [FromQuery(Name = "hub.challenge")] string? reto) =>
        eventos.Verificar(modo, token, reto) is { } respuesta ? Content(respuesta, "text/plain") : Forbid();

    /// <summary>Estados de los mensajes (entregado, leído, fallido). Firma <c>X-Hub-Signature-256</c> con la clave secreta de la app; 401 si no coincide.</summary>
    [HttpPost("eventos")]
    [AllowAnonymous]
    public async Task<IActionResult> Evento(CancellationToken ct)
    {
        using var memoria = new MemoryStream();
        await Request.Body.CopyToAsync(memoria, ct);
        try
        {
            return await eventos.ProcesarAsync(memoria.ToArray(), Request.Headers["X-Hub-Signature-256"].FirstOrDefault(), ct) ? Ok() : Unauthorized();
        }
        catch (System.Text.Json.JsonException)
        {
            return BadRequest();
        }
    }
}
