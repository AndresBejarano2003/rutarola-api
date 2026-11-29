using Microsoft.EntityFrameworkCore;
using RutaRola.Application.Comun;
using RutaRola.Application.Configuracion;
using RutaRola.Domain.Enums;
using RutaRola.Domain.Finanzas;

namespace RutaRola.Application.Finanzas;

/// <summary>Días contratados de una factura esporádica vigente (<c>trayecto</c> <c>""</c> = ambos).</summary>
public record PeriodoEsporadicoDto(Guid FacturaId, string NumeroFactura, string FechaInicio, string FechaFin, string Trayecto, bool PagoAnticipado, bool Pagada);

/// <summary>
/// Situación de servicio de un estudiante en una fecha (solo se devuelven los que tienen algo): <c>inhabilitado</c> por
/// falta de pago (<c>motivo</c> MORA = cuota vencida, solo si el parámetro <c>operacion.estudiantes_en_mora</c> no es 0;
/// PAGO_ANTICIPADO = contratación esporádica que se paga antes de la ruta y aún no se paga, siempre), y <c>esporadico</c>
/// = solo tiene contrataciones esporádicas (ningún contrato mensual ese mes): viaja únicamente en sus <c>periodos</c>.
/// </summary>
public record CondicionEstudianteDto(
    Guid EstudianteId, bool Inhabilitado, string Motivo, string Detalle, bool Esporadico, IReadOnlyList<PeriodoEsporadicoDto> Periodos);

/// <summary><c>modo</c> = el parámetro de mora (0, 1 o 2) para que la pantalla sepa si el inhabilitado se recoge con alerta.</summary>
public record CondicionesEstudiantesDto(string Fecha, int Modo, IReadOnlyList<CondicionEstudianteDto> Estudiantes);

/// <summary>Reglas de inhabilitación y de días de servicio (iguales a <c>finanzas/condiciones-estudiantes.ts</c>).</summary>
public static class ReglasHabilitacion
{
    public const string Mora = "MORA";
    public const string PagoAnticipado = "PAGO_ANTICIPADO";
    public const int ModoSinRestriccion = 0;
    public const int ModoNoSeRecoge = 1;
    public const int ModoConAlerta = 2;

    public static string TextoTrayecto(Trayecto? t) => t switch { Trayecto.Recogida => "RECOGIDA", Trayecto.Entrega => "ENTREGA", _ => "" };

    /// <summary>¿El estudiante viaja ese día en ese trayecto? (el esporádico solo en sus días; los demás siempre).</summary>
    public static bool Viaja(CondicionEstudianteDto? c, DateOnly fecha, Trayecto trayecto)
    {
        if (c is null || !c.Esporadico) return true;
        var texto = fecha.ToString("yyyy-MM-dd");
        return c.Periodos.Any(p => string.CompareOrdinal(p.FechaInicio, texto) <= 0 && string.CompareOrdinal(texto, p.FechaFin) <= 0
            && (p.Trayecto == "" || p.Trayecto == TextoTrayecto(trayecto)));
    }

    /// <summary>¿Se recoge? El inhabilitado solo sale en el recorrido si la empresa eligió "con alerta".</summary>
    public static bool SeRecoge(CondicionEstudianteDto? c, int modo) => c is not { Inhabilitado: true } || modo == ModoConAlerta;

    /// <summary>Cálculo puro sobre las facturas VIGENTES con sus pagos y fechas límite.</summary>
    public static IReadOnlyList<CondicionEstudianteDto> Calcular(
        IReadOnlyList<Factura> facturas, IReadOnlyDictionary<Guid, List<PagoMes>> pagos, Func<Factura, DateOnly, DateOnly> fechaLimite,
        DateOnly hoy, int modo)
    {
        var mes = Periodos.De(hoy);
        var texto = hoy.ToString("yyyy-MM-dd");
        var resultado = new List<CondicionEstudianteDto>();
        foreach (var grupo in facturas.Where(f => f.Estado == EstadoFactura.Vigente).GroupBy(f => f.IdEstudiante))
        {
            string motivo = "", detalle = "";
            var periodos = new List<PeriodoEsporadicoDto>();
            foreach (var f in grupo.OrderBy(f => f.FechaEmision).ThenBy(f => f.NumeroFactura, StringComparer.Ordinal))
            {
                var cuotas = ReglasCuotas.Cuotas(f, pagos.GetValueOrDefault(f.Id) ?? []);
                if (f.Esporadica && f.FechaServicioInicio is { } inicio && f.FechaServicioFin is { } fin)
                {
                    var pagada = cuotas.All(c => c.Pagada);
                    if (fin >= hoy)
                    {
                        periodos.Add(new(f.Id, f.NumeroFactura, inicio.ToString("yyyy-MM-dd"), fin.ToString("yyyy-MM-dd"),
                            TextoTrayecto(f.TrayectoServicio), f.PagoAnticipado, pagada));
                        if (f.PagoAnticipado && !pagada && motivo == "")
                        {
                            motivo = PagoAnticipado;
                            detalle = $"La contratación {f.NumeroFactura} se paga antes de la ruta.";
                        }
                    }
                }
                if (modo != ModoSinRestriccion && motivo != Mora
                    && cuotas.FirstOrDefault(c => !c.Pagada && hoy > fechaLimite(f, c.Periodo)) is { } vencida)
                {
                    motivo = Mora;
                    detalle = f.Esporadica
                        ? $"La contratación {f.NumeroFactura} venció sin pago."
                        : $"Cuota vencida de {Periodos.Nombre(vencida.Periodo, true)} ({f.NumeroFactura}).";
                }
            }
            // Esporádico = tiene contrataciones esporádicas y ningún contrato mensual que cobre este mes.
            var mensualEsteMes = grupo.Any(f => !f.Esporadica && ReglasCuotas.MesesCobrables(f).Contains(mes));
            var esporadico = !mensualEsteMes && grupo.Any(f => f.Esporadica);
            if (motivo == "" && !esporadico && periodos.Count == 0) continue;
            resultado.Add(new(grupo.Key, motivo != "", motivo, detalle, esporadico,
                periodos.OrderBy(p => p.FechaInicio, StringComparer.Ordinal).ToList()));
        }
        return resultado;
    }
}

/// <summary><c>GET /estudiantes/condiciones?fecha=</c>; lo usan también rutas (no agregar inhabilitados) y recorridos.</summary>
public class ServicioHabilitacion(IBaseDatos db, ParametrosEmpresa parametros, TimeProvider reloj)
{
    public async Task<CondicionesEstudiantesDto> CondicionesAsync(DateOnly? fecha, IReadOnlyCollection<Guid>? estudiantes = null, CancellationToken ct = default)
    {
        var hoy = fecha ?? Fechas.Hoy(reloj);
        var modo = await parametros.EstudiantesEnMoraAsync(ct);
        var consulta = db.Facturas.AsNoTracking().Where(f => f.Estado == EstadoFactura.Vigente);
        if (estudiantes is not null)
        {
            consulta = consulta.Where(f => estudiantes.Contains(f.IdEstudiante));
        }
        var facturas = await consulta.ToListAsync(ct);
        var ids = facturas.Select(f => f.Id).ToList();
        var pagos = await ReglasCuotas.PagosAsync(db, ids, ct);
        var dias = await db.ProgramacionesCobro.AsNoTracking().Where(p => ids.Contains(p.IdFactura))
            .ToDictionaryAsync(p => p.IdFactura, p => p.DiaLimitePago, ct);
        var predeterminado = await parametros.DiaLimitePagoAsync(ct);
        var lista = ReglasHabilitacion.Calcular(facturas, pagos,
            (f, periodo) => Cobro.FechaLimite(f, periodo, dias.TryGetValue(f.Id, out var d) ? d : null, predeterminado), hoy, modo);
        return new(hoy.ToString("yyyy-MM-dd"), modo, lista);
    }
}
