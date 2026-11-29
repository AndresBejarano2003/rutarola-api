using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RutaRola.Application.Comun;
using RutaRola.Domain.Enums;
using RutaRola.Domain.Operacion;

using RutaRola.Application.Finanzas;

namespace RutaRola.Application.Operacion;

/// <summary>
/// Estudiante del recorrido, con los datos como estaban al iniciar (<c>Parada</c> del frontend).
/// <c>motivoAusencia</c>: <c>NO_ASISTE</c> | <c>POR_SU_CUENTA</c> | <c>""</c>. <c>aviso</c>: el acudiente avisó desde su
/// portal que no viaja (null si no hay aviso).
/// </summary>
public record ParadaDto(
    Guid EstudianteId, string Estudiante, string Grado, string Direccion, string Acudiente, string TelefonoAcudiente,
    EstadoParada Estado, DateTime? HoraAbordo, DateTime? HoraEntrega, string MotivoAusencia, AvisoParadaDto? Aviso = null,
    string ColegioId = "", string Colegio = "", string DireccionColegio = "", bool InhabilitadoPago = false);

/// <summary>Un colegio del recorrido (la ruta puede atender varios). <c>colegioId</c> <c>""</c> en recorridos anteriores.</summary>
public record ColegioRecorridoDto(string ColegioId, string Nombre, string Direccion);

/// <summary>Foto de perfil actual de un estudiante del recorrido (solo los que tienen foto).</summary>
public record FotoEstudianteDto(Guid EstudianteId, string Foto);

/// <summary><c>empleadoId</c> <c>""</c> cuando el orden lo cambió el administrador desde la ruta.</summary>
public record CambioOrdenDto(string EmpleadoId, string Nombre, DateTime Hora);

/// <summary><c>Recorrido</c> del frontend (tabla <c>viajes_ruta</c>). <c>paradas</c> en el orden de visita.</summary>
public record RecorridoDto(
    Guid Id, Guid AsignacionId, Guid RutaId, DateOnly Fecha, Trayecto Trayecto, EstadoViaje Estado, string Ruta, string Jornada,
    string Colegio, string DireccionColegio, string Vehiculo, Guid ConductorId, string Conductor, string MonitoraId, string Monitora,
    IReadOnlyList<ParadaDto> Paradas, DateTime? Inicio, DateTime? Fin, string IniciadoPor, CambioOrdenDto? OrdenActualizado,
    string Observaciones, DateTime FechaCreacion, DateTime? FechaActualizacion, IReadOnlyList<ColegioRecorridoDto>? Colegios = null);

public record ConteoParadasDto(int Total, int Pendientes, int ABordo, int Entregados, int Ausentes);

public record ResumenRecorridoDto(Guid Id, Trayecto Trayecto, EstadoViaje Estado, DateTime? Inicio, DateTime? Fin, ConteoParadasDto Conteo);

public record CompaneroDto(string Nombre, string Telefono, TipoEmpleado Rol, string Foto = "");

/// <summary>Ruta que el empleado autenticado cubre en la fecha (<c>RutaAsignada</c>).</summary>
/// <summary><c>avisosAusencia</c>: estudiantes de la ruta cuyo acudiente avisó que hoy no viajan (en algún trayecto).</summary>
public record RutaAsignadaDto(
    Guid AsignacionId, Guid RutaId, string Ruta, string Jornada, string Sector, string Colegio, string DireccionColegio,
    string Vehiculo, TipoEmpleado Rol, CompaneroDto? Companero, int Estudiantes, IReadOnlyList<ResumenRecorridoDto> Recorridos,
    int AvisosAusencia = 0, string Horario = "", IReadOnlyList<ColegioRecorridoDto>? Colegios = null,
    IReadOnlyList<Trayecto>? Trayectos = null, string Descripcion = "");

public record SolicitudIniciarRecorrido(Guid? AsignacionId, Trayecto? Trayecto);

/// <summary><c>motivoAusencia</c> solo con <c>estado</c> AUSENTE (NO_ASISTE solo en la recogida).</summary>
public record SolicitudMarcarParadas(IReadOnlyList<Guid>? EstudianteIds, EstadoParada? Estado, MotivoAusencia? MotivoAusencia = null);

public record SolicitudOrdenParadas(IReadOnlyList<Guid>? EstudianteIds);

public record SolicitudFinalizarRecorrido(string? Observaciones);

/// <summary>Historial del administrador. <c>novedad</c>: AUSENCIAS | OBSERVACIONES.</summary>
public record FiltrosRecorrido(
    string? Texto = null, DateOnly? Desde = null, DateOnly? Hasta = null, Guid? RutaId = null, string? Trayecto = null,
    string? Estado = null, string? Novedad = null);

public class ValidadorIniciarRecorrido : AbstractValidator<SolicitudIniciarRecorrido>
{
    public ValidadorIniciarRecorrido()
    {
        RuleFor(x => x.AsignacionId).NotEmpty().WithMessage("Falta la asignación.");
        RuleFor(x => x.Trayecto).NotNull().WithMessage("Indica si es recogida o entrega.");
    }
}

public class ValidadorMarcarParadas : AbstractValidator<SolicitudMarcarParadas>
{
    public ValidadorMarcarParadas()
    {
        RuleFor(x => x.EstudianteIds).NotEmpty().WithMessage("Indica a qué estudiantes aplica el cambio.");
        RuleFor(x => x.Estado).NotNull().WithMessage("Indica el nuevo estado.");
        RuleFor(x => x.MotivoAusencia).Null().When(x => x.Estado != EstadoParada.Ausente)
            .WithMessage("El motivo solo aplica cuando el estudiante no viaja.");
    }
}

public class ValidadorOrdenParadas : AbstractValidator<SolicitudOrdenParadas>
{
    public ValidadorOrdenParadas() =>
        RuleFor(x => x.EstudianteIds).NotNull().WithMessage("Envía el nuevo orden de los estudiantes.");
}

public class ValidadorFinalizarRecorrido : AbstractValidator<SolicitudFinalizarRecorrido>
{
    public ValidadorFinalizarRecorrido() =>
        RuleFor(x => x.Observaciones).MaximumLength(1000).WithMessage("Las observaciones admiten máximo 1000 caracteres.");
}

/// <summary>
/// Recorridos de la Ruta del día (las mismas reglas de <c>RecorridosLocal</c> y <c>recorrido.ts</c>).
/// El empleado sale SIEMPRE del token: un conductor o monitora solo ve y modifica los recorridos de sus
/// asignaciones (datos de menores). El conductor y la monitora comparten el mismo recorrido.
/// </summary>
public class ServicioRecorridos(
    IBaseDatos db, IContextoUsuario contexto, IAvisosRecorrido avisos, TimeProvider reloj, Finanzas.ServicioHabilitacion habilitacion)
{
    private static readonly Dictionary<EstadoParada, EstadoParada[]> Transiciones = new()
    {
        [EstadoParada.Pendiente] = [EstadoParada.ABordo, EstadoParada.Ausente],
        [EstadoParada.ABordo] = [EstadoParada.Entregado, EstadoParada.Pendiente],
        [EstadoParada.Entregado] = [EstadoParada.ABordo],
        [EstadoParada.Ausente] = [EstadoParada.Pendiente],
    };

    private static string NombreEstado(EstadoParada e) => e switch
    {
        EstadoParada.Pendiente => "Pendiente",
        EstadoParada.ABordo => "A bordo",
        EstadoParada.Entregado => "Entregado",
        _ => "No asistió",
    };

    /// <summary>Igual que <c>nombreAusencia</c> del frontend (<c>recorrido.ts</c>).</summary>
    public static string NombreAusencia(MotivoAusencia? motivo, Trayecto trayecto) => (motivo, trayecto) switch
    {
        (Domain.Enums.MotivoAusencia.NoAsiste, _) => "No asiste hoy al colegio",
        (Domain.Enums.MotivoAusencia.PorSuCuenta, Trayecto.Recogida) => "Va al colegio por su cuenta",
        (_, Trayecto.Entrega) => "No viaja en la ruta",
        _ => "No asistió",
    };

    private DateTime Ahora => reloj.GetUtcNow().UtcDateTime;

    private Guid IdEmpleado => contexto.IdEmpleado
        ?? throw new ErrorNegocio("Inicia sesión como conductor o monitora para ver tu ruta.", CodigoError.Prohibido);

    // ---------- Ruta del día (conductor / monitora) ----------

    public async Task<IReadOnlyList<RutaAsignadaDto>> RutasDelDiaAsync(DateOnly fecha, CancellationToken ct = default)
    {
        var empleado = IdEmpleado;
        var asignaciones = await db.AsignacionesRuta.AsNoTracking()
            .Include(a => a.Ruta).ThenInclude(r => r.Colegios).ThenInclude(c => c.Colegio)
            .Include(a => a.Ruta).ThenInclude(r => r.Estudiantes)
            .Include(a => a.Vehiculo).Include(a => a.Conductor).Include(a => a.Monitora)
            .Where(a => a.Activo && a.Ruta.Activo && a.FechaInicio <= fecha && (a.FechaFin == null || a.FechaFin >= fecha)
                && (a.IdConductor == empleado || a.IdMonitora == empleado))
            .ToListAsync(ct);
        var ids = asignaciones.Select(a => a.Id).ToList();
        var recorridos = await db.ViajesRuta.AsNoTracking().Include(v => v.Paradas)
            .Where(v => ids.Contains(v.IdAsignacion) && v.FechaViaje == fecha).ToListAsync(ct);
        var enRutas = asignaciones.SelectMany(a => a.Ruta.Estudiantes.Select(e => e.IdEstudiante)).Distinct().ToList();
        var conAviso = (await db.AvisosAusencia.AsNoTracking().Where(a => a.Fecha == fecha && enRutas.Contains(a.IdEstudiante))
            .Select(a => a.IdEstudiante).ToListAsync(ct)).ToHashSet();
        // Cuántos viajan ese día: sin los esporádicos fuera de sus días ni los inhabilitados que no se recogen.
        var condiciones = await habilitacion.CondicionesAsync(fecha, enRutas, ct);
        var porEstudiante = condiciones.Estudiantes.ToDictionary(c => c.EstudianteId);
        bool Viaja(Guid id) => !porEstudiante.TryGetValue(id, out var c)
            || (ReglasHabilitacion.SeRecoge(c, condiciones.Modo)
                && (ReglasHabilitacion.Viaja(c, fecha, Trayecto.Recogida) || ReglasHabilitacion.Viaja(c, fecha, Trayecto.Entrega)));

        return asignaciones.Select(a =>
            {
                var rol = a.IdConductor == empleado ? TipoEmpleado.Conductor : TipoEmpleado.Monitora;
                var otro = rol == TipoEmpleado.Conductor ? a.Monitora : a.Conductor;
                var colegios = ColegiosDe(a.Ruta);
                return new RutaAsignadaDto(
                    a.Id, a.IdRuta, ServicioRutas.Etiquetar(a.Ruta), ReglasRuta.Jornada(a.Ruta), a.Ruta.Sector ?? "", NombresColegios(colegios),
                    colegios.Count == 1 ? colegios[0].Direccion : "", a.Vehiculo.Placa, rol,
                    otro is null ? null : new CompaneroDto(otro.NombreCompleto, otro.Telefono, otro.TipoEmpleado, otro.Foto ?? ""),
                    a.Ruta.Estudiantes.Count(e => Viaja(e.IdEstudiante)),
                    recorridos.Where(v => v.IdAsignacion == a.Id).OrderBy(v => v.Trayecto).Select(Resumir).ToList(),
                    a.Ruta.Estudiantes.Count(e => conAviso.Contains(e.IdEstudiante)),
                    ReglasAsignacion.Horario(a.HoraInicio, a.HoraFin) is { Length: > 0 } horario ? horario
                        : a.Ruta.HoraDesde is { } d && a.Ruta.HoraHasta is { } h ? ReglasAsignacion.Horario(d, h) : "",
                    colegios, ReglasRuta.Trayectos(ReglasRuta.DeAsignacion(a)), ReglasRuta.Descripcion(a.Ruta));
            })
            // Turnos con horario en orden de hora; luego por jornada y ruta.
            .OrderBy(r => r.Horario.Length == 0 ? "99" : r.Horario, StringComparer.Ordinal)
            .ThenBy(r => Catalogos.OrdenJornada(r.Jornada)).ThenBy(r => r.Ruta, StringComparer.Create(new("es-CO"), false))
            .ToList();
    }

    /// <summary>
    /// Inicia el trayecto de hoy. Si el compañero ya lo inició, devuelve ESE recorrido
    /// (<paramref name="nuevo"/> = false → 200 en vez de 201).
    /// </summary>
    public async Task<(RecorridoDto Recorrido, bool Nuevo)> IniciarAsync(SolicitudIniciarRecorrido s, CancellationToken ct = default)
    {
        var empleado = IdEmpleado;
        var hoy = Fechas.Hoy(reloj);
        var trayecto = s.Trayecto!.Value;
        var asignacion = await db.AsignacionesRuta
            .Include(a => a.Ruta).ThenInclude(r => r.Colegios).ThenInclude(c => c.Colegio)
            .Include(a => a.Ruta).ThenInclude(r => r.Estudiantes)
            .Include(a => a.Vehiculo).Include(a => a.Conductor).Include(a => a.Monitora)
            .FirstOrDefaultAsync(a => a.Id == s.AsignacionId && a.Activo && a.Ruta.Activo && a.FechaInicio <= hoy
                && (a.FechaFin == null || a.FechaFin >= hoy) && (a.IdConductor == empleado || a.IdMonitora == empleado), ct)
            ?? throw new ErrorNegocio("Esta ruta no está asignada a ti para hoy. Consulta con el administrador.", CodigoError.Validacion);
        var ruta = ServicioRutas.Etiquetar(asignacion.Ruta);
        if (!ReglasRuta.Cubre(ReglasRuta.DeAsignacion(asignacion), trayecto))
        {
            throw new ErrorNegocio(
                $"Tu asignación en {ruta} es solo de {(trayecto == Trayecto.Recogida ? "entrega" : "recogida")}.", CodigoError.Validacion);
        }

        if (await BuscarDeHoyAsync(asignacion.Id, hoy, trayecto, ct) is { } existente)
        {
            return (existente, false);
        }
        if (await db.ViajesRuta.AnyAsync(v => v.IdAsignacion == asignacion.Id && v.FechaViaje == hoy && v.Estado == EstadoViaje.EnCurso, ct))
        {
            throw new ErrorNegocio($"Hay un recorrido en curso en {ruta}. Finalízalo antes de iniciar otro.", CodigoError.Duplicado);
        }

        var orden = asignacion.Ruta.Estudiantes.OrderBy(e => e.OrdenRecogida).Select(e => e.IdEstudiante).ToList();
        var estudiantes = await db.Estudiantes.AsNoTracking()
            .Include(e => e.Acudientes).ThenInclude(x => x.Acudiente).Include(e => e.Colegio)
            .Where(e => orden.Contains(e.Id) && e.Activo).ToListAsync(ct);
        var colegiosRuta = ColegiosDe(asignacion.Ruta);
        // El esporádico solo viaja en sus días y trayecto; el inhabilitado por falta de pago no se recoge, salvo que la
        // empresa elija recogerlo con una alerta.
        var condiciones = await habilitacion.CondicionesAsync(hoy, orden, ct);
        var porEstudiante = condiciones.Estudiantes.ToDictionary(c => c.EstudianteId);
        var activos = orden.Select(id => estudiantes.FirstOrDefault(e => e.Id == id)).OfType<Domain.Personas.Estudiante>().ToList();
        if (activos.Count == 0)
        {
            throw new ErrorNegocio($"{ruta} no tiene estudiantes activos.", CodigoError.Validacion);
        }
        var enRuta = activos
            .Where(e => !porEstudiante.TryGetValue(e.Id, out var c)
                || (ReglasHabilitacion.Viaja(c, hoy, trayecto) && ReglasHabilitacion.SeRecoge(c, condiciones.Modo)))
            .ToList();
        if (enRuta.Count == 0)
        {
            throw new ErrorNegocio(
                $"Hoy ningún estudiante de {ruta} viaja en este trayecto (contrataciones esporádicas de otros días o inhabilitados por falta de pago).",
                CodigoError.Validacion);
        }
        if (trayecto == Trayecto.Entrega && asignacion.Ruta.Trayecto is null)
        {
            enRuta.Reverse(); // La entrega de una ruta de ida y regreso la recorre al revés (una ruta de entrega ya está en su orden).
        }

        // Quien en la recogida de hoy (de esta u otra ruta) quedó como "No asiste hoy" no está en el colegio: la entrega
        // lo trae como ausente (se puede deshacer si sí llegó).
        var idsEnRuta = enRuta.Select(e => e.Id).ToList();
        var noAsisten = trayecto == Trayecto.Entrega
            ? (await db.ViajesRuta.AsNoTracking()
                .Where(v => v.FechaViaje == hoy && v.Trayecto == Trayecto.Recogida)
                .SelectMany(v => v.Paradas)
                .Where(p => idsEnRuta.Contains(p.IdEstudiante) && p.Estado == EstadoParada.Ausente
                    && p.MotivoAusencia == Domain.Enums.MotivoAusencia.NoAsiste)
                .Select(p => p.IdEstudiante).ToListAsync(ct)).ToHashSet()
            : [];

        var ahora = Ahora;
        var viaje = new ViajeRuta
        {
            IdRuta = asignacion.IdRuta,
            IdAsignacion = asignacion.Id,
            FechaViaje = hoy,
            Trayecto = trayecto,
            IdConductor = asignacion.IdConductor,
            IdMonitora = asignacion.IdMonitora,
            IdVehiculo = asignacion.IdVehiculo,
            HoraInicio = ahora,
            Estado = EstadoViaje.EnCurso,
            IdIniciadoPor = empleado,
            NombreRuta = ruta,
            Jornada = ReglasRuta.Jornada(asignacion.Ruta),
            NombreColegio = Recortar(NombresColegios(colegiosRuta), 150),
            DireccionColegio = colegiosRuta.Count > 0 ? colegiosRuta[0].Direccion : null,
            DescripcionVehiculo = asignacion.Vehiculo.Placa,
            NombreConductor = asignacion.Conductor.NombreCompleto,
            NombreMonitora = asignacion.Monitora?.NombreCompleto,
            Paradas = enRuta.Select((e, i) =>
            {
                var acudiente = (e.Acudientes.FirstOrDefault(x => x.EsPrincipal) ?? e.Acudientes.FirstOrDefault())?.Acudiente;
                return new ParadaViaje
                {
                    IdEstudiante = e.Id,
                    OrdenRecogida = i + 1,
                    NombreEstudiante = e.NombreCompleto,
                    Grado = Catalogos.NombreGrado(e.Grado),
                    Direccion = e.Direccion,
                    NombreAcudiente = acudiente?.NombreCompleto,
                    TelefonoAcudiente = acudiente?.Telefono,
                    IdColegio = e.IdColegio,
                    NombreColegio = e.Colegio.RazonSocial,
                    DireccionColegio = e.Colegio.Direccion,
                    Estado = noAsisten.Contains(e.Id) ? EstadoParada.Ausente : EstadoParada.Pendiente,
                    MotivoAusencia = noAsisten.Contains(e.Id) ? Domain.Enums.MotivoAusencia.NoAsiste : null,
                    InhabilitadoPago = porEstudiante.TryGetValue(e.Id, out var c) && c.Inhabilitado,
                };
            }).ToList(),
        };
        viaje.Eventos.Add(Evento(TipoEvento.Inicio, $"Inició el trayecto de {(trayecto == Trayecto.Recogida ? "recogida" : "entrega")}."));
        db.ViajesRuta.Add(viaje);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // El compañero lo inició en el mismo instante (índice único): se une a ese.
            db.ViajesRuta.Remove(viaje);
            if (await BuscarDeHoyAsync(asignacion.Id, hoy, trayecto, ct) is { } carrera)
            {
                return (carrera, false);
            }
            throw;
        }
        await AvisarAsync(viaje, ct);
        return (await ObtenerAsync(viaje.Id, ct), true);
    }

    public async Task<RecorridoDto> MarcarAsync(Guid id, SolicitudMarcarParadas s, CancellationToken ct = default)
    {
        // Avisos del acudiente de estos estudiantes (se confirman al marcarlos AUSENTE y se reabren al deshacer).
        var marcados = s.EstudianteIds!.ToList();
        var hoy = Fechas.Hoy(reloj);
        var avisosAcudiente = await db.AvisosAusencia
            .Where(a => marcados.Contains(a.IdEstudiante) && a.Fecha >= hoy.AddDays(-7) && a.Fecha <= hoy).ToListAsync(ct);
        return await ModificarAsync(id, viaje =>
        {
            var ids = s.EstudianteIds!.ToHashSet();
            var paradas = viaje.Paradas.Where(p => ids.Contains(p.IdEstudiante)).OrderBy(p => p.OrdenRecogida).ToList();
            if (paradas.Count == 0)
            {
                throw new ErrorNegocio("El estudiante no hace parte de este recorrido.", CodigoError.NoEncontrado);
            }
            var estado = s.Estado!.Value;
            var motivo = estado == EstadoParada.Ausente ? s.MotivoAusencia : null;
            if (motivo == Domain.Enums.MotivoAusencia.NoAsiste && viaje.Trayecto != Trayecto.Recogida)
            {
                throw new ErrorNegocio("\"No asiste hoy\" se marca en la recogida. En la entrega usa \"No viaja\".", CodigoError.Validacion);
            }
            var ahora = Ahora;
            // Ya ausente con otro motivo: solo se corrige el motivo.
            foreach (var p in paradas.Where(p => p.Estado == estado && estado == EstadoParada.Ausente && p.MotivoAusencia != motivo))
            {
                p.MotivoAusencia = motivo;
                viaje.Eventos.Add(Evento(TipoEvento.CambioParada, $"{p.NombreEstudiante}: {NombreAusencia(motivo, viaje.Trayecto)}."));
            }
            foreach (var p in paradas.Where(p => p.Estado != estado))
            {
                if (!Transiciones[p.Estado].Contains(estado))
                {
                    throw new ErrorNegocio(
                        $"{p.NombreEstudiante}: no se puede pasar de \"{NombreEstado(p.Estado)}\" a \"{NombreEstado(estado)}\".",
                        CodigoError.Validacion);
                }
                switch (estado)
                {
                    case EstadoParada.ABordo:
                        p.HoraRecogida = p.Estado == EstadoParada.Entregado ? p.HoraRecogida : ahora;
                        p.HoraEntrega = null;
                        break;
                    case EstadoParada.Entregado:
                        p.HoraEntrega = ahora;
                        break;
                    default:
                        p.HoraRecogida = null;
                        p.HoraEntrega = null;
                        break;
                }
                p.Estado = estado;
                p.MotivoAusencia = motivo;
                viaje.Eventos.Add(Evento(TipoEvento.CambioParada,
                    $"{p.NombreEstudiante}: {(estado == EstadoParada.Ausente ? NombreAusencia(motivo, viaje.Trayecto) : NombreEstado(estado))}."));
            }
            var empleado = IdEmpleado;
            var quien = empleado == viaje.IdConductor ? viaje.NombreConductor : viaje.NombreMonitora ?? "";
            foreach (var p in paradas)
            {
                foreach (var aviso in avisosAcudiente.Where(a => ServicioAvisosAusencia.Aplica(a, p.IdEstudiante, viaje.FechaViaje, viaje.Trayecto)))
                {
                    if (p.Estado == EstadoParada.Ausente && aviso.IdConfirmadoPor is null)
                    {
                        aviso.IdConfirmadoPor = empleado;
                        aviso.NombreConfirmadoPor = quien;
                        aviso.FechaConfirmacion = Ahora;
                        viaje.Eventos.Add(Evento(TipoEvento.Novedad, $"{quien} confirmó el aviso del acudiente: {p.NombreEstudiante} no viaja."));
                    }
                    else if (p.Estado != EstadoParada.Ausente && aviso.IdConfirmadoPor is not null)
                    {
                        // "Deshacer" o sí viajó: el aviso vuelve a quedar sin confirmar.
                        aviso.IdConfirmadoPor = null;
                        aviso.NombreConfirmadoPor = null;
                        aviso.FechaConfirmacion = null;
                    }
                }
            }
        }, ct);
    }

    public Task<RecorridoDto> ReordenarAsync(Guid id, SolicitudOrdenParadas s, CancellationToken ct = default) =>
        ModificarAsync(id, viaje =>
        {
            var empleado = IdEmpleado;
            var puede = viaje.IdMonitora is { } monitora ? empleado == monitora : empleado == viaje.IdConductor;
            if (!puede)
            {
                throw new ErrorNegocio(
                    viaje.IdMonitora is null
                        ? "Solo el conductor puede cambiar el orden de los estudiantes."
                        : "Solo la monitora puede cambiar el orden de los estudiantes.",
                    CodigoError.Prohibido);
            }

            // Solo se reordenan las paradas por visitar; las visitadas quedan arriba, en su orden.
            var enOrden = viaje.Paradas.OrderBy(p => p.OrdenRecogida).ToList();
            var visitadas = enOrden.Where(p => !PorVisitar(p, viaje.Trayecto)).ToList();
            var pendientes = enOrden.Where(p => PorVisitar(p, viaje.Trayecto)).ToDictionary(p => p.IdEstudiante);
            var ids = s.EstudianteIds!;
            if (ids.Count != pendientes.Count || ids.Distinct().Count() != ids.Count || ids.Any(x => !pendientes.ContainsKey(x)))
            {
                throw new ErrorNegocio("El recorrido cambió mientras ordenabas. Revisa la lista e inténtalo de nuevo.", CodigoError.Conflicto);
            }
            var nuevo = visitadas.Concat(ids.Select(x => pendientes[x])).ToList();
            for (var i = 0; i < nuevo.Count; i++)
            {
                nuevo[i].OrdenRecogida = i + 1;
            }

            var nombre = empleado == viaje.IdConductor ? viaje.NombreConductor : viaje.NombreMonitora ?? "";
            viaje.IdOrdenActualizadoPor = empleado;
            viaje.NombreOrdenActualizadoPor = nombre;
            viaje.FechaOrdenActualizado = Ahora;
            viaje.Eventos.Add(Evento(TipoEvento.Reorden, $"{nombre} cambió el orden de visita."));
        }, ct);

    /// <summary>
    /// El administrador cambió el orden de recogida de la ruta: cada recorrido EN CURSO reordena lo que le falta por
    /// visitar con el nuevo orden (al revés en la entrega); lo visitado queda igual. El personal y quienes lo siguen lo
    /// ven al instante, con el aviso "… cambió el orden".
    /// </summary>
    public async Task AplicarOrdenDeRutaAsync(Guid idRuta, IReadOnlyList<Guid> orden, CancellationToken ct = default)
    {
        var viajes = await db.ViajesRuta.Include(v => v.Paradas)
            .Where(v => v.IdRuta == idRuta && v.Estado == EstadoViaje.EnCurso).ToListAsync(ct);
        if (viajes.Count == 0)
        {
            return;
        }
        var posicion = orden.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        // Solo la entrega de una ruta de ida y regreso va al revés del orden de la ruta.
        var idaYRegreso = await db.Rutas.Where(r => r.Id == idRuta).Select(r => r.Trayecto == null).FirstOrDefaultAsync(ct);
        var nombre = contexto.IdUsuario is { } idUsuario
            ? await db.Usuarios.Where(u => u.Id == idUsuario).Select(u => u.Nombre).FirstOrDefaultAsync(ct)
            : null;
        nombre = string.IsNullOrWhiteSpace(nombre) ? "El administrador" : $"{nombre} (administrador)";
        var cambiados = new List<ViajeRuta>();
        foreach (var viaje in viajes)
        {
            var enOrden = viaje.Paradas.OrderBy(p => p.OrdenRecogida).ToList();
            var faltan = enOrden.Where(p => PorVisitar(p, viaje.Trayecto)).ToList();
            // Los que ya no están en la ruta conservan su lugar relativo al final.
            int Clave(ParadaViaje p) => posicion.TryGetValue(p.IdEstudiante, out var i)
                ? (viaje.Trayecto == Trayecto.Entrega && idaYRegreso ? orden.Count - i : i)
                : int.MaxValue;
            var nuevos = faltan.OrderBy(Clave).ToList();
            if (nuevos.SequenceEqual(faltan))
            {
                continue;
            }
            var final = enOrden.Where(p => !PorVisitar(p, viaje.Trayecto)).Concat(nuevos).ToList();
            for (var i = 0; i < final.Count; i++)
            {
                final[i].OrdenRecogida = i + 1;
            }
            viaje.IdOrdenActualizadoPor = null;
            viaje.NombreOrdenActualizadoPor = Recortar(nombre, 200);
            viaje.FechaOrdenActualizado = Ahora;
            viaje.FechaActualizacion = Ahora;
            viaje.Eventos.Add(Evento(TipoEvento.Reorden, $"{nombre} cambió el orden de recogida de la ruta."));
            cambiados.Add(viaje);
        }
        if (cambiados.Count == 0)
        {
            return;
        }
        await db.SaveChangesAsync(ct);
        foreach (var viaje in cambiados)
        {
            await AvisarAsync(viaje, ct);
        }
    }

    public Task<RecorridoDto> FinalizarAsync(Guid id, SolicitudFinalizarRecorrido s, CancellationToken ct = default) =>
        ModificarAsync(id, viaje =>
        {
            var aBordo = viaje.Paradas.Count(p => p.Estado == EstadoParada.ABordo);
            var pendientes = viaje.Paradas.Count(p => p.Estado == EstadoParada.Pendiente);
            if (aBordo > 0)
            {
                throw new ErrorNegocio(
                    $"{(aBordo == 1 ? "Hay 1 estudiante" : $"Hay {aBordo} estudiantes")} a bordo. Ningún estudiante puede quedar en el vehículo: márcalo como entregado.",
                    CodigoError.Validacion);
            }
            if (pendientes > 0)
            {
                throw new ErrorNegocio(
                    $"{(pendientes == 1 ? "Falta 1 estudiante" : $"Faltan {pendientes} estudiantes")} por marcar como recogido o \"No asistió\".",
                    CodigoError.Validacion);
            }
            viaje.Estado = EstadoViaje.Finalizado;
            viaje.HoraFin = Ahora;
            viaje.Observaciones = Texto.Opcional(s.Observaciones);
            viaje.Eventos.Add(Evento(TipoEvento.Finalizacion, "Finalizó el recorrido."));
        }, ct);

    // ---------- Consulta (empleado de la asignación o administrador) ----------

    /// <summary>
    /// Con <paramref name="todaLaEmpresa"/> (administrador) cualquier recorrido de la empresa; si no, solo
    /// los del empleado del token (403 si es de otra asignación).
    /// </summary>
    public async Task<RecorridoDto> ObtenerAsync(Guid id, bool todaLaEmpresa, CancellationToken ct = default)
    {
        var viaje = await db.ViajesRuta.AsNoTracking().Include(v => v.Paradas).FirstOrDefaultAsync(v => v.Id == id, ct)
            ?? throw new ErrorNegocio("El recorrido no existe o no pertenece a tus rutas.", CodigoError.NoEncontrado);
        if (!todaLaEmpresa && !EsDelEmpleado(viaje, IdEmpleado))
        {
            throw new ErrorNegocio("El recorrido no pertenece a tus rutas.", CodigoError.Prohibido);
        }
        return (await MapearAsync([viaje], ct))[0];
    }

    private Task<RecorridoDto> ObtenerAsync(Guid id, CancellationToken ct) => ObtenerAsync(id, false, ct);

    /// <summary>
    /// Fotos ACTUALES de los estudiantes del recorrido, para que la monitora y el conductor los reconozcan. Van aparte
    /// del recorrido (que se vuelve a pedir en cada marca) para que el teléfono las descargue una sola vez por pantalla.
    /// Mismo acceso que <see cref="ObtenerAsync(Guid, bool, CancellationToken)"/>: son datos de menores.
    /// </summary>
    public async Task<IReadOnlyList<FotoEstudianteDto>> FotosAsync(Guid id, bool todaLaEmpresa, CancellationToken ct = default)
    {
        var viaje = await db.ViajesRuta.AsNoTracking().Include(v => v.Paradas).FirstOrDefaultAsync(v => v.Id == id, ct)
            ?? throw new ErrorNegocio("El recorrido no existe o no pertenece a tus rutas.", CodigoError.NoEncontrado);
        if (!todaLaEmpresa && !EsDelEmpleado(viaje, IdEmpleado))
        {
            throw new ErrorNegocio("El recorrido no pertenece a tus rutas.", CodigoError.Prohibido);
        }
        var ids = viaje.Paradas.Select(p => p.IdEstudiante).ToList();
        return await db.Estudiantes.AsNoTracking().Where(e => ids.Contains(e.Id) && e.Foto != null)
            .Select(e => new FotoEstudianteDto(e.Id, e.Foto!)).ToListAsync(ct);
    }

    /// <summary>Historial del administrador: del más reciente al más antiguo.</summary>
    public async Task<ListaPaginada<RecorridoDto>> ListarAsync(FiltrosRecorrido f, Paginacion paginacion, CancellationToken ct = default)
    {
        var consulta = db.ViajesRuta.AsNoTracking();
        if (Texto.Opcional(f.Texto) is { } texto)
        {
            var busqueda = Busqueda.Normalizar(texto);
            consulta = consulta.Where(v =>
                FuncionesBd.SinTildes(v.NombreRuta + " " + v.NombreColegio + " " + v.DescripcionVehiculo + " " + v.NombreConductor
                    + " " + (v.NombreMonitora ?? "")).Contains(busqueda)
                || v.Paradas.Any(p => FuncionesBd.SinTildes(p.NombreEstudiante).Contains(busqueda)));
        }
        if (f.Desde is { } desde)
        {
            consulta = consulta.Where(v => v.FechaViaje >= desde);
        }
        if (f.Hasta is { } hasta)
        {
            consulta = consulta.Where(v => v.FechaViaje <= hasta);
        }
        if (f.RutaId is { } ruta)
        {
            consulta = consulta.Where(v => v.IdRuta == ruta);
        }
        if (TextoEnum.Leer<Trayecto>(f.Trayecto) is { } trayecto)
        {
            consulta = consulta.Where(v => v.Trayecto == trayecto);
        }
        if (TextoEnum.Leer<EstadoViaje>(f.Estado) is { } estado)
        {
            consulta = consulta.Where(v => v.Estado == estado);
        }
        consulta = Texto.Opcional(f.Novedad) switch
        {
            "AUSENCIAS" => consulta.Where(v => v.Paradas.Any(p => p.Estado == EstadoParada.Ausente)),
            "OBSERVACIONES" => consulta.Where(v => v.Observaciones != null && v.Observaciones != ""),
            _ => consulta,
        };

        var total = await consulta.CountAsync(ct);
        var viajes = await consulta.OrderByDescending(v => v.FechaViaje).ThenByDescending(v => v.HoraInicio).ThenByDescending(v => v.Id)
            .Skip(paginacion.Omitir).Take(paginacion.TamanoValido).Include(v => v.Paradas).ToListAsync(ct);
        return new ListaPaginada<RecorridoDto>(await MapearAsync(viajes, ct), total, paginacion.PaginaValida, paginacion.TamanoValido);
    }

    // ---------- Ayudas ----------

    private async Task<RecorridoDto> ModificarAsync(Guid id, Action<ViajeRuta> cambio, CancellationToken ct)
    {
        var empleado = IdEmpleado;
        var viaje = await db.ViajesRuta.Include(v => v.Paradas).FirstOrDefaultAsync(v => v.Id == id, ct);
        if (viaje is null || !EsDelEmpleado(viaje, empleado))
        {
            throw new ErrorNegocio("El recorrido no existe o no pertenece a tus rutas.", CodigoError.NoEncontrado);
        }
        if (viaje.Estado != EstadoViaje.EnCurso)
        {
            throw new ErrorNegocio("Este recorrido ya fue finalizado y no se puede modificar.", CodigoError.Validacion);
        }
        cambio(viaje);
        // Marca el recorrido como modificado aunque solo cambien sus paradas (el compañero lo detecta por la fecha).
        viaje.FechaActualizacion = Ahora;
        await db.SaveChangesAsync(ct);
        await AvisarAsync(viaje, ct);
        return await ObtenerAsync(id, ct);
    }

    /// <summary>Aviso en tiempo real al compañero, al administrador y a los acudientes de los estudiantes del recorrido.</summary>
    private async Task AvisarAsync(ViajeRuta viaje, CancellationToken ct)
    {
        if (contexto.IdEmpresa is not { } empresa)
        {
            return;
        }
        var estudiantes = viaje.Paradas.Select(p => p.IdEstudiante).ToList();
        var acudientes = await db.EstudiantesAcudientes.AsNoTracking().Where(x => estudiantes.Contains(x.IdEstudiante))
            .Select(x => x.IdAcudiente).Distinct().ToListAsync(ct);
        Guid[] empleados = viaje.IdMonitora is { } monitora ? [viaje.IdConductor, monitora] : [viaje.IdConductor];
        await avisos.RecorridoActualizadoAsync(
            empresa, new AvisoRecorrido(viaje.Id, viaje.FechaActualizacion ?? viaje.FechaCreacion, viaje.Estado, empleados, acudientes), ct);
    }

    private async Task<RecorridoDto?> BuscarDeHoyAsync(Guid idAsignacion, DateOnly fecha, Trayecto trayecto, CancellationToken ct)
    {
        var viaje = await db.ViajesRuta.AsNoTracking().Include(v => v.Paradas)
            .FirstOrDefaultAsync(v => v.IdAsignacion == idAsignacion && v.FechaViaje == fecha && v.Trayecto == trayecto, ct);
        return viaje is null ? null : (await MapearAsync([viaje], ct))[0];
    }

    private static bool EsDelEmpleado(ViajeRuta v, Guid empleado) => v.IdConductor == empleado || v.IdMonitora == empleado;

    /// <summary>RECOGIDA: faltan las PENDIENTES; ENTREGA: las PENDIENTES y las A BORDO (aún no llegan a su casa).</summary>
    private static bool PorVisitar(ParadaViaje p, Trayecto trayecto) =>
        p.Estado == EstadoParada.Pendiente || (trayecto == Trayecto.Entrega && p.Estado == EstadoParada.ABordo);

    private Evento Evento(TipoEvento tipo, string descripcion) =>
        new() { TipoEvento = tipo, Descripcion = descripcion, IdUsuario = contexto.IdUsuario, FechaEvento = Ahora };

    /// <summary>Igual que el JSON de los enums (<c>NoAsiste</c> → <c>NO_ASISTE</c>); sin motivo = <c>""</c>.</summary>
    public static string TextoMotivo(MotivoAusencia? motivo) => motivo switch
    {
        Domain.Enums.MotivoAusencia.NoAsiste => "NO_ASISTE",
        Domain.Enums.MotivoAusencia.PorSuCuenta => "POR_SU_CUENTA",
        _ => "",
    };

    private static ResumenRecorridoDto Resumir(ViajeRuta v) => new(v.Id, v.Trayecto, v.Estado, v.HoraInicio, v.HoraFin, Contar(v.Paradas));

    private static ConteoParadasDto Contar(IReadOnlyCollection<ParadaViaje> paradas) => new(
        paradas.Count,
        paradas.Count(p => p.Estado == EstadoParada.Pendiente),
        paradas.Count(p => p.Estado == EstadoParada.ABordo),
        paradas.Count(p => p.Estado == EstadoParada.Entregado),
        paradas.Count(p => p.Estado == EstadoParada.Ausente));

    private async Task<IReadOnlyList<RecorridoDto>> MapearAsync(IReadOnlyList<ViajeRuta> viajes, CancellationToken ct)
    {
        var avisos = await ServicioAvisosAusencia.DeRecorridosAsync(db, viajes, ct);
        return viajes.Select(v => Mapear(v, avisos)).ToList();
    }

    private static AvisoParadaDto? Aviso(IReadOnlyList<Domain.Operacion.AvisoAusencia> avisos, ViajeRuta v, Guid idEstudiante) =>
        avisos.FirstOrDefault(a => ServicioAvisosAusencia.Aplica(a, idEstudiante, v.FechaViaje, v.Trayecto)) is { } a
            ? new AvisoParadaDto(a.Id, a.Motivo, a.Nota ?? "", a.Acudiente.NombreCompleto, a.FechaCreacion, a.IdConfirmadoPor is not null,
                a.NombreConfirmadoPor ?? "")
            : null;

    private static RecorridoDto Mapear(ViajeRuta v, IReadOnlyList<Domain.Operacion.AvisoAusencia> avisos) => new(
        v.Id, v.IdAsignacion, v.IdRuta, v.FechaViaje, v.Trayecto, v.Estado, v.NombreRuta, v.Jornada, v.NombreColegio,
        v.DireccionColegio ?? "", v.DescripcionVehiculo, v.IdConductor, v.NombreConductor, v.IdMonitora?.ToString() ?? "",
        v.NombreMonitora ?? "",
        v.Paradas.OrderBy(p => p.OrdenRecogida).Select(p => new ParadaDto(
            p.IdEstudiante, p.NombreEstudiante, p.Grado, p.Direccion, p.NombreAcudiente ?? "", p.TelefonoAcudiente ?? "",
            p.Estado, p.HoraRecogida, p.HoraEntrega, TextoMotivo(p.MotivoAusencia), Aviso(avisos, v, p.IdEstudiante),
            p.IdColegio?.ToString() ?? "", p.NombreColegio ?? v.NombreColegio, p.DireccionColegio ?? v.DireccionColegio ?? "",
            p.InhabilitadoPago)).ToList(),
        v.HoraInicio, v.HoraFin, v.IdIniciadoPor?.ToString() ?? "",
        v.FechaOrdenActualizado is { } hora
            ? new CambioOrdenDto(v.IdOrdenActualizadoPor?.ToString() ?? "", v.NombreOrdenActualizadoPor ?? "", hora)
            : null,
        v.Observaciones ?? "", v.FechaCreacion, v.FechaActualizacion,
        // Colegios en el orden en que aparecen sus estudiantes (los recorridos anteriores tienen uno solo, sin id).
        v.Paradas.OrderBy(p => p.OrdenRecogida)
            .Select(p => new ColegioRecorridoDto(p.IdColegio?.ToString() ?? "", p.NombreColegio ?? v.NombreColegio, p.DireccionColegio ?? v.DireccionColegio ?? ""))
            .DistinctBy(c => c.ColegioId).ToList());

    /// <summary>Colegios de la ruta en su orden.</summary>
    private static IReadOnlyList<ColegioRecorridoDto> ColegiosDe(Ruta r) =>
        r.Colegios.OrderBy(c => c.Orden).Select(c => new ColegioRecorridoDto(c.IdColegio.ToString(), c.Colegio.RazonSocial, c.Colegio.Direccion)).ToList();

    private static string NombresColegios(IReadOnlyList<ColegioRecorridoDto> colegios) => string.Join(" · ", colegios.Select(c => c.Nombre));

    private static string Recortar(string texto, int maximo) => texto.Length <= maximo ? texto : texto[..(maximo - 1)] + "…";
}
