using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RutaRola.Application.Comun;
using RutaRola.Application.Suscripciones;
using RutaRola.Domain.Enums;
using RutaRola.Domain.Finanzas;

namespace RutaRola.Application.Finanzas;

/// <summary>
/// Pasarela de la empresa (<c>inicio/configuracion/pagos-en-linea</c>). Los secretos NUNCA se devuelven: solo si están
/// guardados (<c>tieneSecreto…</c>). <c>ambiente</c>: PRUEBAS (<c>pub_test_</c>) | PRODUCCION (<c>pub_prod_</c>) | <c>""</c>.
/// <c>secretosLegibles</c> = false si la clave de cifrado del servidor cambió y hay que volver a escribirlos.
/// </summary>
public record PasarelaPagoDto(
    string LlavePublica, string Ambiente, bool TieneSecretoIntegridad, bool TieneSecretoEventos, string NombreComercio, string Estado,
    Guid EmpresaId, bool CifradoDisponible, bool SecretosLegibles);

/// <summary>Secretos vacíos = conservar los guardados. <c>estado</c> ACTIVO = los acudientes ven "Pagar en línea".</summary>
public record SolicitudPasarelaPago(string? LlavePublica, string? SecretoIntegridad, string? SecretoEventos, string? Estado);

/// <summary>Pago en línea de un acudiente (lista del administrador y respuesta al acudiente).</summary>
public record PagoEnLineaDto(
    Guid Id, string Referencia, Guid FacturaId, string NumeroFactura, string NombreAcudiente, string NombreEstudiante, IReadOnlyList<string> Periodos,
    decimal Valor, EstadoPagoEnLinea Estado, string Ambiente, string IdTransaccion, string MetodoPago, Guid? ReciboId, string NumeroRecibo,
    string Detalle, DateTime FechaCreacion, DateTime? FechaAplicacion);

/// <summary><c>desde</c>/<c>hasta</c>: fecha de creación (Colombia).</summary>
public record FiltrosPagoEnLinea(string? Texto = null, string? Estado = null, DateOnly? Desde = null, DateOnly? Hasta = null);

/// <summary>Meses (<c>YYYY-MM</c>) con saldo de una factura vigente del acudiente del token.</summary>
public record SolicitudPagoEnLinea(Guid? FacturaId, IReadOnlyList<string>? Periodos);

/// <summary><c>url</c> = Web Checkout de Wompi con la llave de la EMPRESA (el navegador va allí).</summary>
public record CheckoutPagoEnLineaDto(string Referencia, string Url, decimal Valor);

public class ValidadorSolicitudPasarelaPago : AbstractValidator<SolicitudPasarelaPago>
{
    public ValidadorSolicitudPasarelaPago()
    {
        RuleFor(x => x.LlavePublica).NotEmpty().WithMessage("Escribe la llave pública de Wompi.")
            .Matches("^pub_(test|prod)_[A-Za-z0-9]{8,100}$").WithMessage("La llave pública empieza por pub_test_ o pub_prod_.");
        RuleFor(x => x.SecretoIntegridad).Matches("^(test|prod)_integrity_[A-Za-z0-9]{8,200}$")
            .When(x => !string.IsNullOrWhiteSpace(x.SecretoIntegridad))
            .WithMessage("El secreto de integridad empieza por test_integrity_ o prod_integrity_.");
        RuleFor(x => x.SecretoEventos).Matches("^(test|prod)_events_[A-Za-z0-9]{8,200}$")
            .When(x => !string.IsNullOrWhiteSpace(x.SecretoEventos))
            .WithMessage("El secreto de eventos empieza por test_events_ o prod_events_.");
        RuleFor(x => x.Estado).EstadoRegistroValido();
    }
}

public class ValidadorSolicitudPagoEnLinea : AbstractValidator<SolicitudPagoEnLinea>
{
    public ValidadorSolicitudPagoEnLinea()
    {
        RuleFor(x => x.FacturaId).NotEmpty().WithMessage("Elige la factura que vas a pagar.");
        RuleFor(x => x.Periodos).NotEmpty().WithMessage("Elige al menos un mes.")
            .Must(p => p is null || p.Count <= 24).WithMessage("Puedes pagar máximo 24 meses a la vez.");
        RuleForEach(x => x.Periodos).Must(Periodos.EsValido).WithMessage("Indica los meses como AAAA-MM.");
    }
}

/// <summary>
/// Pagos en línea de los acudientes a SU empresa de transporte. Cada empresa conecta su propia cuenta de Wompi (el dinero
/// llega directo a ella; RutaRola nunca lo recibe): llave pública + secretos de integridad y de eventos, cifrados en la BD.
/// El acudiente elige meses con saldo de una factura, paga en el Web Checkout de Wompi y, cuando Wompi lo aprueba (evento
/// firmado en <c>/pagos/wompi/eventos/{idEmpresa}</c> o consulta al volver), el servidor crea el recibo (medio PAGO_EN_LINEA).
/// El valor lo calcula el servidor (saldo de los meses), nunca el navegador. Función de plan <see cref="FuncionPlan.PagosEnLinea"/>.
/// </summary>
public class ServicioPagosEnLinea(
    IBaseDatos db, IContextoUsuario contexto, CifradoSecretos cifrado, IPasarelaPagos pasarela, ServicioSuscripcion suscripcion,
    ServicioRecibos recibos, IOptions<OpcionesWompi> wompi, TimeProvider reloj, ILogger<ServicioPagosEnLinea> logger)
{
    private const string Moneda = "COP";

    // --- Configuración de la empresa ------------------------------------------------------------

    public async Task<PasarelaPagoDto> ObtenerPasarelaAsync(CancellationToken ct = default)
    {
        var p = await db.PasarelasPago.AsNoTracking().FirstOrDefaultAsync(ct);
        var idEmpresa = contexto.IdEmpresa ?? throw new ErrorNegocio("No tienes acceso a esta operación.", CodigoError.Prohibido);
        if (p is null) return new PasarelaPagoDto("", "", false, false, "", EstadoRegistro.Inactivo, idEmpresa, cifrado.Disponible, true);
        var legibles = (p.SecretoIntegridad.Length == 0 || cifrado.Descifrar(p.SecretoIntegridad) is not null)
            && (p.SecretoEventos.Length == 0 || cifrado.Descifrar(p.SecretoEventos) is not null);
        return new PasarelaPagoDto(
            p.LlavePublica, Ambiente(p.LlavePublica), p.SecretoIntegridad.Length > 0, p.SecretoEventos.Length > 0, p.NombreComercio ?? "",
            EstadoRegistro.Texto(p.Activo), idEmpresa, cifrado.Disponible, legibles);
    }

    public async Task<PasarelaPagoDto> GuardarPasarelaAsync(SolicitudPasarelaPago s, CancellationToken ct = default)
    {
        var p = await db.PasarelasPago.FirstOrDefaultAsync(ct);
        var nueva = p is null;
        p ??= new PasarelaPagoEmpresa();
        var llave = s.LlavePublica!.Trim();
        var prefijo = llave.StartsWith("pub_prod_", StringComparison.Ordinal) ? "prod_" : "test_";
        var integridad = Texto.Opcional(s.SecretoIntegridad);
        var eventos = Texto.Opcional(s.SecretoEventos);
        foreach (var secreto in new[] { integridad, eventos }.OfType<string>())
        {
            if (!secreto.StartsWith(prefijo, StringComparison.Ordinal))
            {
                throw new ErrorNegocio(prefijo == "prod_"
                    ? "La llave pública es de producción (pub_prod_): los secretos también deben ser de producción (prod_…)."
                    : "La llave pública es de pruebas (pub_test_): los secretos también deben ser de pruebas (test_…).", CodigoError.Validacion);
            }
        }
        // Al pasar de pruebas a producción (o al revés) los secretos guardados ya no sirven.
        var cambioAmbiente = !nueva && Ambiente(p.LlavePublica) != Ambiente(llave);
        if (cambioAmbiente && (integridad is null || eventos is null))
        {
            throw new ErrorNegocio("Cambiaste el ambiente de la llave: escribe también los dos secretos de ese ambiente.", CodigoError.Validacion);
        }

        if (llave != p.LlavePublica || string.IsNullOrEmpty(p.NombreComercio))
        {
            string? comercio;
            try
            {
                comercio = await pasarela.ComercioAsync(llave, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "No se pudo validar la llave pública con Wompi");
                throw new ErrorNegocio("No se pudo comprobar la llave con Wompi. Intenta de nuevo en unos minutos.", CodigoError.Validacion);
            }
            p.NombreComercio = comercio ?? throw new ErrorNegocio(
                "Wompi no reconoce esa llave pública. Cópiala de nuevo de tu panel de Wompi (Desarrolladores › Llaves del API).", CodigoError.Validacion);
        }
        p.LlavePublica = llave;
        if (integridad is not null) p.SecretoIntegridad = cifrado.Cifrar(integridad);
        if (eventos is not null) p.SecretoEventos = cifrado.Cifrar(eventos);

        var activar = EstadoRegistro.EsActivo(s.Estado);
        if (activar && (cifrado.Descifrar(p.SecretoIntegridad) is null || cifrado.Descifrar(p.SecretoEventos) is null))
        {
            throw new ErrorNegocio("Para activar los pagos en línea escribe el secreto de integridad y el secreto de eventos.", CodigoError.Validacion);
        }
        p.Activo = activar;
        if (nueva) db.PasarelasPago.Add(p);
        await db.SaveChangesAsync(ct);
        return await ObtenerPasarelaAsync(ct);
    }

    /// <summary>La empresa del contexto recibe pagos en línea: pasarela activa con secretos legibles y plan con la función.</summary>
    public async Task<bool> DisponibleAsync(CancellationToken ct = default) =>
        await PasarelaActivaAsync(ct) is not null && await suscripcion.TieneFuncionAsync(FuncionPlan.PagosEnLinea, ct);

    private async Task<(PasarelaPagoEmpresa Pasarela, string Integridad, string Eventos)?> PasarelaActivaAsync(CancellationToken ct)
    {
        var p = await db.PasarelasPago.AsNoTracking().FirstOrDefaultAsync(x => x.Activo, ct);
        if (p is null || cifrado.Descifrar(p.SecretoIntegridad) is not { } integridad || cifrado.Descifrar(p.SecretoEventos) is not { } eventos)
        {
            return null;
        }
        return (p, integridad, eventos);
    }

    // --- Acudiente (portal) ---------------------------------------------------------------------

    public async Task<CheckoutPagoEnLineaDto> CrearPagoAsync(SolicitudPagoEnLinea s, CancellationToken ct = default)
    {
        var idAcudiente = contexto.IdAcudiente ?? throw new ErrorNegocio("No tienes acceso a esta operación.", CodigoError.Prohibido);
        var activa = await PasarelaActivaAsync(ct);
        if (activa is not { } a || !await suscripcion.TieneFuncionAsync(FuncionPlan.PagosEnLinea, ct))
        {
            throw new ErrorNegocio("Tu empresa de transporte aún no recibe pagos en línea. Págale por los medios de siempre.", CodigoError.Validacion);
        }
        var factura = await db.Facturas.Include(f => f.Acudiente)
            .FirstOrDefaultAsync(f => f.Id == s.FacturaId && f.IdAcudiente == idAcudiente, ct) ?? throw ErrorNegocio.NoEncontrado("La factura");
        if (factura.Estado != EstadoFactura.Vigente)
        {
            throw new ErrorNegocio($"La factura {factura.NumeroFactura} está anulada.", CodigoError.Validacion);
        }
        var pagos = await ReglasCuotas.PagosAsync(db, [factura.Id], ct);
        var cuotas = ReglasCuotas.Cuotas(factura, pagos.GetValueOrDefault(factura.Id) ?? []);
        var meses = s.Periodos!.Select(Periodos.Leer).Distinct().Order().ToList();
        decimal total = 0;
        foreach (var mes in meses)
        {
            var cuota = cuotas.FirstOrDefault(c => c.Periodo == mes);
            if (cuota is null || cuota.Pagada)
            {
                throw new ErrorNegocio(
                    $"{Periodos.Nombre(mes, true)} no tiene saldo pendiente en la factura {factura.NumeroFactura}.", CodigoError.Validacion);
            }
            total += cuota.Saldo;
        }
        var centavos = (long)Math.Round(total * 100, MidpointRounding.AwayFromZero);
        var pago = new PagoEnLinea
        {
            Referencia = $"RRA-{Guid.CreateVersion7():N}"[..36], IdFactura = factura.Id, IdAcudiente = idAcudiente,
            Periodos = string.Join(',', meses.Select(Periodos.Texto)), ValorCentavos = centavos, Ambiente = Ambiente(a.Pasarela.LlavePublica) == "PRODUCCION" ? "prod" : "test",
            NumeroFactura = factura.NumeroFactura, NombreAcudiente = factura.NombreAcudiente, NombreEstudiante = factura.NombreEstudiante,
        };
        db.PagosEnLinea.Add(pago);
        await db.SaveChangesAsync(ct);

        var retorno = $"{wompi.Value.UrlRetorno.TrimEnd('/')}/#/portal/pagos?pago={pago.Referencia}";
        var parametros = new List<(string, string)>
        {
            ("public-key", a.Pasarela.LlavePublica), ("currency", Moneda), ("amount-in-cents", centavos.ToString()),
            ("reference", pago.Referencia), ("signature:integrity", FirmasWompi.Integridad(pago.Referencia, centavos, Moneda, a.Integridad)),
            ("redirect-url", retorno),
        };
        if (Texto.Opcional(factura.Acudiente.Correo) is { } correo) parametros.Add(("customer-data:email", correo));
        if (Texto.Opcional(factura.Acudiente.Telefono) is { } telefono && telefono.All(char.IsAsciiDigit) && telefono.Length == 10)
        {
            parametros.Add(("customer-data:phone-number", telefono));
            parametros.Add(("customer-data:phone-number-prefix", "+57"));
        }
        parametros.Add(("customer-data:full-name", factura.NombreAcudiente));
        return new CheckoutPagoEnLineaDto(pago.Referencia, FirmasWompi.UrlCheckout(parametros), centavos / 100m);
    }

    /// <summary>
    /// Al volver de Wompi (<c>?pago=&amp;id=</c>): consulta la transacción en Wompi con la llave de la empresa (no confía en
    /// la redirección) y la aplica. Sin id solo devuelve el estado (lo actualiza el evento).
    /// </summary>
    public async Task<PagoEnLineaDto> VerificarAsync(string referencia, SolicitudVerificacionPago s, CancellationToken ct = default)
    {
        var idAcudiente = contexto.IdAcudiente ?? throw new ErrorNegocio("No tienes acceso a esta operación.", CodigoError.Prohibido);
        var pago = await db.PagosEnLinea.AsNoTracking().FirstOrDefaultAsync(p => p.Referencia == referencia && p.IdAcudiente == idAcudiente, ct)
            ?? throw ErrorNegocio.NoEncontrado("El pago");
        if (Texto.Opcional(s.IdTransaccion) is { } id && pago.Estado == EstadoPagoEnLinea.Pendiente
            && await db.PasarelasPago.AsNoTracking().Select(p => p.LlavePublica).FirstOrDefaultAsync(ct) is { Length: > 0 } llave)
        {
            TransaccionPasarela? t = null;
            try
            {
                t = await pasarela.ConsultarAsync(llave, id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "No se pudo consultar la transacción del pago en línea en Wompi");
            }
            if (t is not null && t.Referencia == referencia) await AplicarAsync(t, ct);
        }
        return (await Dtos(db.PagosEnLinea.AsNoTracking().Where(p => p.Id == pago.Id), ct))[0];
    }

    // --- Administrador ----------------------------------------------------------------------------

    public async Task<ListaPaginada<PagoEnLineaDto>> ListarAsync(FiltrosPagoEnLinea f, Paginacion paginacion, CancellationToken ct = default)
    {
        var consulta = db.PagosEnLinea.AsNoTracking();
        if (TextoEnum.Leer<EstadoPagoEnLinea>(f.Estado) is { } estado) consulta = consulta.Where(p => p.Estado == estado);
        else if (f.Estado == "SIN_APLICAR") consulta = consulta.Where(p => p.Estado == EstadoPagoEnLinea.Aprobado && p.IdRecibo == null);
        if (f.Desde is { } desde)
        {
            var inicio = DateTime.SpecifyKind(desde.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc) - Fechas.DesfaseColombia;
            consulta = consulta.Where(p => p.FechaCreacion >= inicio);
        }
        if (f.Hasta is { } hasta)
        {
            var fin = DateTime.SpecifyKind(hasta.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc) - Fechas.DesfaseColombia;
            consulta = consulta.Where(p => p.FechaCreacion < fin);
        }
        if (Texto.Opcional(f.Texto) is { } texto)
        {
            var busqueda = Busqueda.Normalizar(texto);
            consulta = consulta.Where(p => FuncionesBd.SinTildes(
                p.Referencia + " " + p.NumeroFactura + " " + p.NombreAcudiente + " " + p.NombreEstudiante + " " + (p.IdTransaccion ?? "")).Contains(busqueda));
        }
        var total = await consulta.CountAsync(ct);
        var items = await Dtos(consulta.OrderByDescending(p => p.FechaCreacion).ThenByDescending(p => p.Id)
            .Skip(paginacion.Omitir).Take(paginacion.TamanoValido), ct);
        return new ListaPaginada<PagoEnLineaDto>(items, total, paginacion.PaginaValida, paginacion.TamanoValido);
    }

    // --- Evento de Wompi (anónimo, con la empresa de la URL ya en el contexto) --------------------------

    /// <summary>false = la empresa no tiene pasarela o la firma no coincide con SU secreto de eventos (401).</summary>
    public async Task<bool> ProcesarEventoAsync(JsonElement evento, CancellationToken ct = default)
    {
        var p = await db.PasarelasPago.AsNoTracking().FirstOrDefaultAsync(ct);
        if (p is null || cifrado.Descifrar(p.SecretoEventos) is not { } secreto || !FirmasWompi.EventoValido(evento, secreto))
        {
            logger.LogWarning("Evento de Wompi de una empresa con firma inválida o sin pasarela");
            return false;
        }
        if (FirmasWompi.Transaccion(evento) is { } t) await AplicarAsync(t, ct);
        return true;
    }

    /// <summary>
    /// Aplica una transacción a su pago (idempotente: eventos repetidos, fuera de orden o el evento y la consulta a la vez).
    /// Aprobado → recibo por los meses pagados; si ya no se puede (un mes se pagó por otro lado) se abona al saldo; si
    /// tampoco, queda APROBADO sin recibo con el motivo y la campana avisa al administrador.
    /// </summary>
    private async Task AplicarAsync(TransaccionPasarela t, CancellationToken ct)
    {
        var pago = await db.PagosEnLinea.FirstOrDefaultAsync(p => p.Referencia == t.Referencia, ct);
        if (pago is null || pago.FechaAplicacion is not null) return;
        if (t.ValorCentavos != pago.ValorCentavos || !t.Moneda.Equals(Moneda, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Transacción de Wompi {Referencia} con valor o moneda distintos al pago en línea", pago.Referencia);
            return;
        }
        var estado = t.Estado.ToUpperInvariant() switch
        {
            "APPROVED" => EstadoPagoEnLinea.Aprobado,
            "DECLINED" => EstadoPagoEnLinea.Rechazado,
            "VOIDED" => EstadoPagoEnLinea.Anulado,
            "ERROR" => EstadoPagoEnLinea.Error,
            _ => EstadoPagoEnLinea.Pendiente,
        };
        var metodo = Texto.Opcional(t.MetodoPago);
        if (estado != EstadoPagoEnLinea.Aprobado)
        {
            pago.Estado = estado;
            pago.IdTransaccion = t.Id;
            pago.MetodoPago = metodo;
            await db.SaveChangesAsync(ct);
            return;
        }

        // Solo uno aplica (el evento y la consulta pueden llegar a la vez): marca la fecha de aplicación de forma atómica.
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var reclamado = await db.PagosEnLinea.Where(p => p.Id == pago.Id && p.FechaAplicacion == null).ExecuteUpdateAsync(u => u
            .SetProperty(p => p.FechaAplicacion, ahora).SetProperty(p => p.Estado, EstadoPagoEnLinea.Aprobado)
            .SetProperty(p => p.IdTransaccion, t.Id).SetProperty(p => p.MetodoPago, metodo), ct);
        if (reclamado == 0) return;
        pago.FechaAplicacion = ahora;
        pago.Estado = EstadoPagoEnLinea.Aprobado;
        pago.IdTransaccion = t.Id;
        pago.MetodoPago = metodo;

        var periodos = pago.Periodos.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var observacion = $"Pago en línea con Wompi{(metodo is null ? "" : $" ({metodo})")}. Referencia {pago.Referencia}.";
        SolicitudRecibo Solicitud(AplicacionRecibo aplicacion) => new(
            pago.IdFactura, null, Fechas.Hoy(reloj), pago.ValorCentavos / 100m, MetodoPago.PagoEnLinea, t.Id.Length > 40 ? t.Id[..40] : t.Id,
            EstadoRegistro.Activo, observacion, aplicacion, aplicacion == AplicacionRecibo.Meses ? periodos : null);
        try
        {
            pago.IdRecibo = (await recibos.CrearAsync(Solicitud(AplicacionRecibo.Meses), ct)).Id;
        }
        catch (ErrorNegocio)
        {
            try
            {
                pago.IdRecibo = (await recibos.CrearAsync(Solicitud(AplicacionRecibo.Saldo), ct)).Id;
                pago.Detalle = "Los meses elegidos ya estaban pagados: el valor se abonó al saldo de la factura.";
            }
            catch (ErrorNegocio ex)
            {
                pago.Detalle = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                logger.LogWarning("Pago en línea {Referencia} aprobado sin recibo", pago.Referencia);
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task<IReadOnlyList<PagoEnLineaDto>> Dtos(IQueryable<PagoEnLinea> consulta, CancellationToken ct) =>
        (await consulta.Select(p => new { Pago = p, NumeroRecibo = p.Recibo == null ? null : p.Recibo.Numero }).ToListAsync(ct))
        .Select(x => new PagoEnLineaDto(
            x.Pago.Id, x.Pago.Referencia, x.Pago.IdFactura, x.Pago.NumeroFactura, x.Pago.NombreAcudiente, x.Pago.NombreEstudiante,
            x.Pago.Periodos.Split(',', StringSplitOptions.RemoveEmptyEntries), x.Pago.ValorCentavos / 100m, x.Pago.Estado,
            x.Pago.Ambiente == "prod" ? "PRODUCCION" : "PRUEBAS", x.Pago.IdTransaccion ?? "", x.Pago.MetodoPago ?? "", x.Pago.IdRecibo,
            x.NumeroRecibo ?? "", x.Pago.Detalle ?? "", x.Pago.FechaCreacion, x.Pago.FechaAplicacion))
        .ToList();

    private static string Ambiente(string llave) =>
        llave.StartsWith("pub_prod_", StringComparison.Ordinal) ? "PRODUCCION" : llave.StartsWith("pub_test_", StringComparison.Ordinal) ? "PRUEBAS" : "";
}
