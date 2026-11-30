using Microsoft.AspNetCore.Mvc;
using RutaRola.Api.Seguridad;
using RutaRola.Application.Configuracion;
using RutaRola.Domain.Seguridad;

namespace RutaRola.Api.Controllers;

/// <summary>Parámetros de la empresa del token (día límite de pago, días de alerta…).</summary>
[RequierePermiso(Permisos.ConfiguracionGestionar)]
public class ConfiguracionController(ServicioConfiguracion servicio) : ControladorApi
{
    [HttpGet]
    public Task<IReadOnlyList<ParametroDto>> Listar(CancellationToken ct) => servicio.ListarAsync(ct);

    [HttpPut("{clave}")]
    public Task<ParametroDto> Actualizar(string clave, SolicitudParametro solicitud, CancellationToken ct) =>
        servicio.ActualizarAsync(clave, solicitud, ct);
}

/// <summary>
/// Formato de los PDF (facturas, recibos, cotizaciones) de la empresa del token. Lo lee cualquier usuario de la empresa
/// que genera documentos; solo el administrador lo cambia.
/// </summary>
[Route("api/v1/configuracion/documentos")]
public class FormatoDocumentosController(ServicioFormatoDocumentos servicio) : ControladorApi
{
    [HttpGet]
    public Task<FormatoDocumentosDto> Obtener(CancellationToken ct) => servicio.ObtenerAsync(ct);

    [HttpPut]
    [RequierePermiso(Permisos.ConfiguracionGestionar)]
    public Task<FormatoDocumentosDto> Actualizar(SolicitudFormatoDocumentos solicitud, CancellationToken ct) => servicio.ActualizarAsync(solicitud, ct);
}

/// <summary>
/// Cuenta de Wompi de la empresa para los pagos en línea de sus acudientes (<c>inicio/configuracion/pagos-en-linea</c>).
/// Los secretos nunca se devuelven. Guardar exige el plan con PAGOS_EN_LINEA.
/// </summary>
[Route("api/v1/configuracion/pagos-en-linea")]
[RequierePermiso(Permisos.ConfiguracionGestionar)]
public class PagosEnLineaConfiguracionController(RutaRola.Application.Finanzas.ServicioPagosEnLinea servicio) : ControladorApi
{
    [HttpGet]
    public Task<RutaRola.Application.Finanzas.PasarelaPagoDto> Obtener(CancellationToken ct) => servicio.ObtenerPasarelaAsync(ct);

    [HttpPut]
    [RequiereFuncionPlan(RutaRola.Application.Suscripciones.FuncionPlan.PagosEnLinea)]
    public Task<RutaRola.Application.Finanzas.PasarelaPagoDto> Guardar(
        RutaRola.Application.Finanzas.SolicitudPasarelaPago solicitud, CancellationToken ct) => servicio.GuardarPasarelaAsync(solicitud, ct);
}
