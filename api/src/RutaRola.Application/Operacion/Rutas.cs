using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RutaRola.Application.Comun;
using RutaRola.Application.Finanzas;
using RutaRola.Domain.Enums;
using RutaRola.Domain.Operacion;

namespace RutaRola.Application.Operacion;

/// <summary>
/// Trayecto y franja de las rutas (las mismas reglas de <c>ruta.ts</c> del frontend). Una ruta de ida y regreso
/// (<c>AMBOS</c>) es de UNA jornada y la entrega la recorre al revés. Una ruta por horario es de recogida (casa → colegio)
/// o de entrega (colegio → casa) y lleva estudiantes de cualquier jornada cuyo curso ENTRA (recogida) o SALE (entrega)
/// del colegio dentro de su franja (ambas horas incluidas); su orden es el de ese trayecto. Un estudiante no puede estar en
/// dos rutas activas que hagan el mismo trayecto.
/// </summary>
public static class ReglasRuta
{
    public const string Ambos = "AMBOS";

    /// <summary><c>AMBOS</c>/<c>""</c>/null → null; <c>RECOGIDA</c>/<c>ENTREGA</c> → el trayecto.</summary>
    public static Trayecto? Leer(string? texto) => texto?.Trim().ToUpperInvariant() switch
    {
        "RECOGIDA" => Trayecto.Recogida,
        "ENTREGA" => Trayecto.Entrega,
        _ => null,
    };

    public static string Texto(Trayecto? t) => t switch { Trayecto.Recogida => "RECOGIDA", Trayecto.Entrega => "ENTREGA", _ => Ambos };

    public static bool EsValido(string? texto) => string.IsNullOrWhiteSpace(texto) || texto.Trim().ToUpperInvariant() is Ambos or "RECOGIDA" or "ENTREGA";

    /// <summary>¿Hace ese trayecto? (null = los dos).</summary>
    public static bool Cubre(Trayecto? t, Trayecto trayecto) => t is null || t == trayecto;

    /// <summary>¿Comparten algún trayecto?</summary>
    public static bool SeCruzan(Trayecto? a, Trayecto? b) => a is null || b is null || a == b;

    public static IReadOnlyList<Trayecto> Trayectos(Trayecto? t) => t is { } uno ? [uno] : [Trayecto.Recogida, Trayecto.Entrega];

    /// <summary>Trayecto que hace la asignación: el de la ruta (si es por horario) o el que se eligió.</summary>
    public static Trayecto? DeAsignacion(AsignacionRuta a) => a.Ruta.Trayecto ?? a.Trayecto;

    /// <summary>Hora que cuenta del curso: la de entrada para la recogida, la de salida para la entrega.</summary>
    public static TimeOnly HoraCurso(ColegioCurso c, Trayecto t) => t == Trayecto.Recogida ? c.HoraEntrada : c.HoraSalida;

    public static bool CursoEnFranja(ColegioCurso c, Trayecto t, TimeOnly desde, TimeOnly hasta, string? jornada) =>
        c.Activo && (string.IsNullOrEmpty(jornada) || c.Jornada == jornada) && HoraCurso(c, t) >= desde && HoraCurso(c, t) <= hasta;

    /// <summary><c>Recogida 06:00–07:00</c> / <c>Entrega 14:30–15:30 · Única</c> / <c>Jornada Mañana</c>.</summary>
    public static string Descripcion(Ruta r)
    {
        if (r.Trayecto is not { } t)
        {
            return $"Jornada {r.Jornada}";
        }
        var franja = r.HoraDesde is { } d && r.HoraHasta is { } h ? $" {d:HH\\:mm}–{h:HH\\:mm}" : "";
        return $"{(t == Trayecto.Recogida ? "Recogida" : "Entrega")}{franja}{(r.Jornada.Length > 0 ? $" · {r.Jornada}" : "")}";
    }

    /// <summary>Jornada para los recorridos e informes: la de la ruta o "Varias" (ruta por horario sin filtro).</summary>
    public static string Jornada(Ruta r) => r.Jornada.Length > 0 ? r.Jornada : "Varias";

    public static TimeOnly? LeerHora(string? texto) =>
        TimeOnly.TryParseExact(texto?.Trim(), "HH:mm", out var h) ? h : null;
}

/// <summary>
/// <c>colegioIds</c>: los colegios que atiende (todos de la jornada), en orden; <c>colegioId</c> = el primero (lo leen
/// las versiones anteriores de la app). <c>estudianteIds</c> en el orden de recogida (la entrega lo recorre al revés).
/// </summary>
/// <c>trayecto</c> AMBOS (ida y regreso, por jornada) | RECOGIDA | ENTREGA (por horario, con <c>horaDesde</c>/<c>horaHasta</c>).
public record RutaDto(
    Guid Id, string Codigo, string Nombre, Guid ColegioId, IReadOnlyList<Guid> ColegioIds, string Jornada, string Sector,
    IReadOnlyList<Guid> EstudianteIds, string Estado, string Observaciones, DateTime FechaCreacion, DateTime? FechaActualizacion,
    string Trayecto = ReglasRuta.Ambos, string HoraDesde = "", string HoraHasta = "");

/// <summary>
/// <c>codigo</c> lo genera el servidor al crear (<c>R-01</c>, <c>R-02</c>…) y no cambia: el que llegue se ignora.
/// <c>colegioIds</c> (uno o varios); sin él vale <c>colegioId</c> (versiones anteriores de la app).
/// </summary>
public record SolicitudRuta(
    string? Codigo, string? Nombre, Guid? ColegioId, string? Jornada, string? Sector, IReadOnlyList<Guid>? EstudianteIds,
    string? Estado, string? Observaciones, IReadOnlyList<Guid>? ColegioIds = null,
    string? Trayecto = null, string? HoraDesde = null, string? HoraHasta = null)
{
    /// <summary>Null = ida y regreso.</summary>
    public Domain.Enums.Trayecto? TrayectoRuta => ReglasRuta.Leer(Trayecto);

    /// <summary>Los colegios pedidos: <c>colegioIds</c> o, si no llega, <c>colegioId</c>.</summary>
    public IReadOnlyList<Guid> Colegios => ColegioIds is { Count: > 0 } ids ? ids : ColegioId is { } id && id != Guid.Empty ? [id] : [];
}

/// <summary><c>texto</c> busca en código, nombre y sector; <c>estudianteId</c> = rutas que llevan a ese estudiante.</summary>
public record FiltrosRuta(string? Texto = null, Guid? ColegioId = null, string? Jornada = null, string? Estado = null, Guid? EstudianteId = null);

public class ValidadorSolicitudRuta : AbstractValidator<SolicitudRuta>
{
    public ValidadorSolicitudRuta()
    {
        RuleFor(x => x.Nombre).NotEmpty().WithMessage("Ingresa el nombre de la ruta.")
            .MaximumLength(60).WithMessage("El nombre admite máximo 60 caracteres.");
        RuleFor(x => x.Colegios).NotEmpty().WithMessage("Agrega al menos un colegio a la ruta.")
            .Must(ids => ids.Distinct().Count() == ids.Count).WithMessage("Un colegio aparece dos veces en la ruta.")
            .Must(ids => ids.Count <= 20).WithMessage("Una ruta admite máximo 20 colegios.")
            .OverridePropertyName("colegioIds");
        RuleFor(x => x.Trayecto).Must(ReglasRuta.EsValido).WithMessage("El trayecto debe ser AMBOS, RECOGIDA o ENTREGA.");
        RuleFor(x => x.Jornada).NotEmpty().When(x => x.TrayectoRuta is null).WithMessage("Selecciona la jornada.");
        RuleFor(x => x.Jornada).Must(j => string.IsNullOrWhiteSpace(j) || Catalogos.Jornadas.Contains(j.Trim()))
            .WithMessage("La jornada no es válida.");
        RuleFor(x => x.HoraDesde).Must(h => ReglasRuta.LeerHora(h) is not null).When(x => x.TrayectoRuta is not null)
            .WithMessage("Indica desde qué hora (HH:mm) entran o salen los estudiantes de la ruta.");
        RuleFor(x => x.HoraHasta).Must(h => ReglasRuta.LeerHora(h) is not null).When(x => x.TrayectoRuta is not null)
            .WithMessage("Indica hasta qué hora (HH:mm) entran o salen los estudiantes de la ruta.");
        RuleFor(x => x.HoraHasta).Must((x, h) => ReglasRuta.LeerHora(h) >= ReglasRuta.LeerHora(x.HoraDesde))
            .When(x => x.TrayectoRuta is not null && ReglasRuta.LeerHora(x.HoraDesde) is not null && ReglasRuta.LeerHora(x.HoraHasta) is not null)
            .WithMessage("La hora final de la franja no puede ser anterior a la inicial.");
        RuleFor(x => x.Sector).NotEmpty().WithMessage("Ingresa los barrios o sectores de la ruta.")
            .MaximumLength(200).WithMessage("El sector admite máximo 200 caracteres.");
        RuleFor(x => x.EstudianteIds).Must(ids => ids is null || ids.Distinct().Count() == ids.Count)
            .WithMessage("Un estudiante aparece dos veces en la ruta.");
        RuleFor(x => x.Estado).EstadoRegistroValido();
        RuleFor(x => x.Observaciones).MaximumLength(500).WithMessage("Las observaciones admiten máximo 500 caracteres.");
    }
}

/// <summary>
/// Rutas, sus colegios y sus estudiantes en orden de recogida. El código es un consecutivo por empresa que asigna el
/// servidor (<see cref="PrefijoCodigo"/>); una ruta puede atender varios colegios de su jornada (cada colegio nuevo debe
/// tener cursos activos en ella); los estudiantes deben ser de esos colegios y de la jornada de la ruta (los que ya
/// estaban se conservan aunque su jornada cambie) y no pueden estar en otra ruta activa de la misma jornada; no se
/// elimina con asignaciones. Si el administrador cambia el orden de recogida, los recorridos EN CURSO de la ruta
/// reordenan lo que les falta por visitar y el personal lo ve al instante.
/// </summary>
public class ServicioRutas(IBaseDatos db, ServicioRecorridos recorridos, Finanzas.ServicioHabilitacion habilitacion) : ServicioCrud<Ruta, RutaDto, SolicitudRuta, FiltrosRuta>(db)
{
    /// <summary>Nuevo orden de recogida guardado en esta petición (para los recorridos en curso).</summary>
    private IReadOnlyList<Guid>? ordenCambiado;

    protected override string Entidad => "La ruta";
    protected override DbSet<Ruta> Conjunto => Db.Rutas;

    /// <summary>Consecutivo de las rutas: <c>R-01</c>, <c>R-02</c>… (sigue tras el mayor existente, también los anteriores).</summary>
    public const string PrefijoCodigo = "R";

    /// <summary><c>R-01 · Norte</c> (<c>etiquetaRuta</c>).</summary>
    public static string Etiquetar(Ruta r) => $"{r.Codigo} · {r.Nombre}";

    protected override IQueryable<Ruta> Filtrar(IQueryable<Ruta> consulta, FiltrosRuta f)
    {
        if (Texto.Opcional(f.Texto) is { } texto)
        {
            var busqueda = Busqueda.Normalizar(texto);
            consulta = consulta.Where(r => FuncionesBd.SinTildes(r.Codigo + " " + r.Nombre + " " + (r.Sector ?? "")).Contains(busqueda));
        }
        if (f.ColegioId is { } colegio)
        {
            consulta = consulta.Where(r => r.Colegios.Any(x => x.IdColegio == colegio));
        }
        if (Texto.Opcional(f.Jornada) is { } jornada)
        {
            // Las rutas por horario sin jornada llevan cualquiera.
            consulta = consulta.Where(r => r.Jornada == jornada || (r.Trayecto != null && r.Jornada == ""));
        }
        if (Texto.Opcional(f.Estado) is { } estado)
        {
            var activo = EstadoRegistro.EsActivo(estado);
            consulta = consulta.Where(r => r.Activo == activo);
        }
        if (f.EstudianteId is { } estudiante)
        {
            consulta = consulta.Where(r => r.Estudiantes.Any(e => e.IdEstudiante == estudiante));
        }
        return consulta;
    }

    /// <summary>Código en orden "natural" (R-2 antes de R-10).</summary>
    protected override IOrderedQueryable<Ruta> Ordenar(IQueryable<Ruta> consulta) =>
        consulta.OrderBy(r => r.Codigo.Length).ThenBy(r => r.Codigo).ThenBy(r => r.Id);

    protected override IQueryable<Ruta> Incluir(IQueryable<Ruta> consulta) => consulta.Include(r => r.Estudiantes).Include(r => r.Colegios);

    protected override string Etiqueta(Ruta r) => Etiquetar(r);

    protected override Task<IReadOnlyList<RutaDto>> MapearAsync(IReadOnlyList<Ruta> registros, bool detalle, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RutaDto>>(registros.Select(r =>
        {
            var colegios = ColegiosEnOrden(r);
            return new RutaDto(
            r.Id, r.Codigo, r.Nombre, colegios.FirstOrDefault(), colegios, r.Jornada, r.Sector ?? "",
            r.Estudiantes.OrderBy(e => e.OrdenRecogida).Select(e => e.IdEstudiante).ToList(),
            EstadoRegistro.Texto(r.Activo), r.Observaciones ?? "", r.FechaCreacion, r.FechaActualizacion,
            ReglasRuta.Texto(r.Trayecto), Hora(r.HoraDesde), Hora(r.HoraHasta));
        }).ToList());

    private static string Hora(TimeOnly? h) => h is { } v ? v.ToString("HH:mm") : "";

    /// <summary>Ids de los colegios de la ruta en su orden.</summary>
    public static IReadOnlyList<Guid> ColegiosEnOrden(Ruta r) => r.Colegios.OrderBy(c => c.Orden).Select(c => c.IdColegio).ToList();

    protected override async Task AplicarAsync(Ruta r, SolicitudRuta s, bool nuevo, CancellationToken ct)
    {
        var idActual = nuevo ? (Guid?)null : r.Id;
        var trayecto = s.TrayectoRuta;
        var jornada = s.Jornada?.Trim() ?? "";
        var desde = trayecto is null ? null : ReglasRuta.LeerHora(s.HoraDesde);
        var hasta = trayecto is null ? null : ReglasRuta.LeerHora(s.HoraHasta);
        var idsColegio = s.Colegios;
        var colegios = await Db.Colegios.Include(c => c.Cursos).Where(c => idsColegio.Contains(c.Id)).ToListAsync(ct);
        if (colegios.Count != idsColegio.Count)
        {
            throw ErrorNegocio.NoEncontrado("El colegio");
        }
        // Las reglas por jornada o por franja se exigen a lo que se agrega; lo que ya estaba se conserva si la ruta no
        // cambió de tipo ni de franja.
        var mismoCriterio = !nuevo && r.Trayecto == trayecto && r.HoraDesde == desde && r.HoraHasta == hasta
            && (trayecto is null ? r.Jornada == jornada : r.Jornada == jornada || jornada == "");
        bool EnCriterio(ColegioCurso c) => trayecto is { } t
            ? ReglasRuta.CursoEnFranja(c, t, desde!.Value, hasta!.Value, jornada)
            : c.Activo && c.Jornada == jornada;
        var textoCriterio = trayecto is { } tt
            ? $"que {(tt == Trayecto.Recogida ? "entren" : "salgan")} entre {desde:HH\\:mm} y {hasta:HH\\:mm}{(jornada.Length > 0 ? $" en la jornada {jornada}" : "")}"
            : $"en la jornada {jornada}";
        var sinCursos = colegios
            .Where(c => !(mismoCriterio && r.Colegios.Any(x => x.IdColegio == c.Id)) && !c.Cursos.Any(EnCriterio))
            .Select(c => c.RazonSocial).ToList();
        if (sinCursos.Count > 0)
        {
            throw new ErrorNegocio(
                $"{string.Join(", ", sinCursos)} no {(sinCursos.Count == 1 ? "tiene" : "tienen")} cursos activos {textoCriterio}.",
                CodigoError.Validacion);
        }
        var ids = s.EstudianteIds ?? [];
        var estudiantes = await Db.Estudiantes.Where(e => ids.Contains(e.Id))
            .Select(e => new { e.Id, e.IdColegio, e.Jornada, e.Grado, e.PrimerNombre, e.PrimerApellido }).ToListAsync(ct);
        if (estudiantes.Count != ids.Count)
        {
            throw new ErrorNegocio("Uno o más estudiantes no existen o fueron eliminados.", CodigoError.NoEncontrado);
        }
        if (estudiantes.Any(e => !idsColegio.Contains(e.IdColegio)))
        {
            var nombres = idsColegio.Select(id => colegios.First(c => c.Id == id).RazonSocial).ToList();
            throw new ErrorNegocio(
                nombres.Count == 1
                    ? $"Todos los estudiantes de la ruta deben ser del {nombres[0]}."
                    : $"Todos los estudiantes de la ruta deben ser de sus colegios: {string.Join(", ", nombres)}.",
                CodigoError.Validacion);
        }

        // Solo estudiantes de la jornada de la ruta, o cuyo curso entra/sale en su franja (los que ya iban se conservan).
        var fuera = estudiantes
            .Where(e => !(mismoCriterio && r.Estudiantes.Any(x => x.IdEstudiante == e.Id)))
            .Where(e => trayecto is null
                ? e.Jornada != jornada
                : !colegios.First(c => c.Id == e.IdColegio).Cursos.Any(c => c.Grado == e.Grado && c.Jornada == e.Jornada && EnCriterio(c)))
            .Select(e => $"{e.PrimerNombre} {e.PrimerApellido} ({e.Jornada})").ToList();
        if (fuera.Count > 0)
        {
            throw new ErrorNegocio(
                trayecto is null
                    ? $"La ruta es de la jornada {jornada} y estos estudiantes son de otra: {string.Join(", ", fuera)}."
                    : $"Estos estudiantes no {(trayecto == Trayecto.Recogida ? "entran al" : "salen del")} colegio entre {desde:HH\\:mm} y {hasta:HH\\:mm}" +
                      $"{(jornada.Length > 0 ? $" en la jornada {jornada}" : "")}: {string.Join(", ", fuera)}.",
                CodigoError.Validacion);
        }

        // Inhabilitados por falta de pago: no se pueden agregar (los que ya iban se conservan, marcados en la pantalla).
        var nuevos = ids.Where(id => r.Estudiantes.All(x => x.IdEstudiante != id)).ToList();
        if (nuevos.Count > 0)
        {
            var condiciones = await habilitacion.CondicionesAsync(null, nuevos, ct);
            var inhabilitados = condiciones.Estudiantes.Where(c => c.Inhabilitado)
                .Select(c => estudiantes.First(e => e.Id == c.EstudianteId)).Select(e => $"{e.PrimerNombre} {e.PrimerApellido}").ToList();
            if (inhabilitados.Count > 0)
            {
                throw new ErrorNegocio(
                    $"{string.Join(", ", inhabilitados)} {(inhabilitados.Count == 1 ? "está inhabilitado" : "están inhabilitados")} por falta de pago. " +
                    "Registra el pago para agregarlo a la ruta.", CodigoError.Validacion);
            }
        }

        var activa = EstadoRegistro.EsActivo(s.Estado);
        if (activa && ids.Count > 0)
        {
            // Un estudiante no puede estar en dos rutas activas que hagan el mismo trayecto.
            var choque = await Db.Rutas
                .Where(x => x.Id != idActual && x.Activo && (trayecto == null || x.Trayecto == null || x.Trayecto == trayecto)
                    && x.Estudiantes.Any(e => ids.Contains(e.IdEstudiante)))
                .FirstOrDefaultAsync(ct);
            if (choque is not null)
            {
                throw new ErrorNegocio(
                    $"Uno o más estudiantes ya están en la ruta {Etiquetar(choque)} ({ReglasRuta.Descripcion(choque)}), que hace el mismo trayecto. " +
                    "Quítalos de esa ruta primero.",
                    CodigoError.Validacion);
            }
        }

        if (nuevo)
        {
            r.Codigo = await Consecutivos.SiguienteAsync(Db.Rutas.Select(x => x.Codigo), PrefijoCodigo, ct, digitos: 2);
        }
        r.Nombre = s.Nombre!.Trim();
        r.Jornada = jornada;
        r.Trayecto = trayecto;
        r.HoraDesde = desde;
        r.HoraHasta = hasta;
        r.Sector = s.Sector!.Trim();
        r.Activo = activa;
        r.Observaciones = Texto.Opcional(s.Observaciones);

        r.Colegios.RemoveAll(c => !idsColegio.Contains(c.IdColegio));
        for (var i = 0; i < idsColegio.Count; i++)
        {
            var enRuta = r.Colegios.FirstOrDefault(c => c.IdColegio == idsColegio[i]);
            if (enRuta is null)
            {
                enRuta = new RutaColegio { IdColegio = idsColegio[i] };
                r.Colegios.Add(enRuta);
            }
            enRuta.Orden = i + 1;
        }

        var ordenAnterior = r.Estudiantes.OrderBy(e => e.OrdenRecogida).Select(e => e.IdEstudiante).ToList();
        ordenCambiado = !nuevo && !ordenAnterior.SequenceEqual(ids) ? ids : null;
        r.Estudiantes.RemoveAll(e => !ids.Contains(e.IdEstudiante));
        for (var i = 0; i < ids.Count; i++)
        {
            var enRuta = r.Estudiantes.FirstOrDefault(e => e.IdEstudiante == ids[i]);
            if (enRuta is null)
            {
                enRuta = new RutaEstudiante { IdEstudiante = ids[i] };
                r.Estudiantes.Add(enRuta);
            }
            enRuta.OrdenRecogida = i + 1;
        }
    }

    /// <summary>El orden de recogida cambió: los recorridos en curso de la ruta reordenan lo que falta (aviso en tiempo real).</summary>
    protected override async Task DespuesDeGuardarAsync(Ruta r, bool nuevo, CancellationToken ct)
    {
        if (ordenCambiado is { } orden)
        {
            ordenCambiado = null;
            await recorridos.AplicarOrdenDeRutaAsync(r.Id, orden, ct);
        }
    }

    public override async Task<string?> MotivoNoEliminarAsync(Guid id, CancellationToken ct = default)
    {
        var total = await Db.AsignacionesRuta.CountAsync(a => a.IdRuta == id, ct);
        return total > 0
            ? $"No se puede eliminar: la ruta tiene {total} asignación(es) de vehículo y conductor. Cámbiala a Inactiva."
            : null;
    }
}
