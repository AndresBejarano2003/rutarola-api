using RutaRola.Domain.Comun;
using RutaRola.Domain.Comunicacion;
using RutaRola.Domain.Enums;
using RutaRola.Domain.Personas;
using RutaRola.Domain.Seguridad;

namespace RutaRola.Domain.Operacion;

public class Colegio : EntidadEmpresa
{
    public string Nit { get; set; } = "";
    public string RazonSocial { get; set; } = "";
    public string Direccion { get; set; } = "";
    public string? Telefono { get; set; }
    public string? PersonaContacto { get; set; }
    public decimal? Latitud { get; set; }
    public decimal? Longitud { get; set; }
    public bool Activo { get; set; } = true;
    public List<ColegioCurso> Cursos { get; set; } = [];
}

public class ColegioCurso
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid IdColegio { get; set; }
    public Colegio Colegio { get; set; } = null!;
    public string Grado { get; set; } = "";
    /// <summary>Mañana, Tarde o Única: un grado puede ofrecerse en varias jornadas con distinto horario.</summary>
    public string Jornada { get; set; } = "Única";
    public TimeOnly HoraEntrada { get; set; }
    public TimeOnly HoraSalida { get; set; }
    public bool Activo { get; set; } = true;
}

public class Vehiculo : EntidadEmpresa
{
    public string Placa { get; set; } = "";
    public string NumeroInterno { get; set; } = "";
    public TipoVehiculo Tipo { get; set; }
    public string Marca { get; set; } = "";
    /// <summary>Línea del vehículo (columna <c>modelo</c> del diagrama inicial).</summary>
    public string? Linea { get; set; }
    /// <summary>Año modelo (el frontend lo llama <c>modelo</c>).</summary>
    public int Anio { get; set; }
    public string? Color { get; set; }
    public int Capacidad { get; set; }
    public string? Observaciones { get; set; }
    public bool Activo { get; set; } = true;
    /// <summary>Data URL JPG/PNG/WebP (mismas reglas que la foto de las personas); null = sin foto.</summary>
    public string? Foto { get; set; }
    public List<DocumentoVehiculo> Documentos { get; set; } = [];
}

/// <summary>
/// Historial de los documentos del vehículo: cada SOAT, revisión, tarjeta o póliza que se renueva queda como un
/// registro con su PDF. El vencimiento vigente de cada tipo (<see cref="DocumentoVehiculo"/>) es el mayor del historial.
/// </summary>
public class HistorialDocumentoVehiculo : EntidadEmpresa
{
    public Guid IdVehiculo { get; set; }
    public Vehiculo Vehiculo { get; set; } = null!;
    public TipoDocumentoVehiculo TipoDocumento { get; set; }
    public string? NumeroDocumento { get; set; }
    /// <summary>Aseguradora, CDA, secretaría de movilidad…</summary>
    public string? Entidad { get; set; }
    public DateOnly? FechaExpedicion { get; set; }
    public DateOnly FechaVencimiento { get; set; }
    public string? Observaciones { get; set; }
    public Guid? IdArchivo { get; set; }
    public Archivo? Archivo { get; set; }
}

/// <summary>
/// El acudiente avisa desde su portal que su estudiante no viaja en la ruta una fecha (NO_ASISTE: no va al colegio,
/// ambos trayectos; POR_SU_CUENTA: va pero no en la ruta, en <see cref="Trayecto"/> o en los dos si es null). La
/// monitora o el conductor lo ven en el recorrido y lo confirman al marcarlo AUSENTE.
/// </summary>
public class AvisoAusencia : EntidadEmpresa
{
    public Guid IdEstudiante { get; set; }
    public Estudiante Estudiante { get; set; } = null!;
    public Guid IdAcudiente { get; set; }
    public Acudiente Acudiente { get; set; } = null!;
    public DateOnly Fecha { get; set; }
    /// <summary>null = recogida y entrega.</summary>
    public Trayecto? Trayecto { get; set; }
    public MotivoAusencia Motivo { get; set; }
    public string? Nota { get; set; }
    /// <summary>Quién lo confirmó en el recorrido (conductor o monitora) y cuándo.</summary>
    public Guid? IdConfirmadoPor { get; set; }
    public string? NombreConfirmadoPor { get; set; }
    public DateTime? FechaConfirmacion { get; set; }
}

/// <summary>
/// Novedad del vehículo reportada por el conductor o la monitora desde su app (avería, daño, llantas…). El
/// administrador la ve en el vehículo y en la campana, la pasa a EN_PROCESO y la cierra como RESUELTA con su respuesta.
/// </summary>
public class NovedadVehiculo : EntidadEmpresa
{
    public Guid IdVehiculo { get; set; }
    public Vehiculo Vehiculo { get; set; } = null!;
    /// <summary>Empleado que la reportó (null si la registró el administrador).</summary>
    public Guid? IdEmpleado { get; set; }
    public Empleado? Empleado { get; set; }
    /// <summary>Snapshot del nombre de quien reportó.</summary>
    public string NombreReporta { get; set; } = "";
    public TipoNovedadVehiculo Tipo { get; set; }
    public GravedadNovedad Gravedad { get; set; } = GravedadNovedad.Media;
    public string Descripcion { get; set; } = "";
    public int? Kilometraje { get; set; }
    public EstadoNovedadVehiculo Estado { get; set; } = EstadoNovedadVehiculo.Pendiente;
    /// <summary>Qué se hizo (obligatoria al resolver).</summary>
    public string? Respuesta { get; set; }
    public string? NombreAtiende { get; set; }
    public DateTime? FechaAtencion { get; set; }
    /// <summary>Foto o PDF de soporte.</summary>
    public Guid? IdArchivo { get; set; }
    public Archivo? Archivo { get; set; }
}

/// <summary>SOAT, técnico-mecánica, tarjeta de operación y pólizas: uno vigente por tipo.</summary>
public class DocumentoVehiculo
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid IdVehiculo { get; set; }
    public Vehiculo Vehiculo { get; set; } = null!;
    public TipoDocumentoVehiculo TipoDocumento { get; set; }
    public string? NumeroDocumento { get; set; }
    public DateOnly FechaVencimiento { get; set; }
    public Guid? IdArchivo { get; set; }
    public Archivo? Archivo { get; set; }
}

public class Ruta : EntidadEmpresa
{
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    /// <summary>
    /// Ida y regreso (<see cref="Trayecto"/> null): la jornada de sus estudiantes. Por horario: filtro opcional ("" = todas).
    /// </summary>
    public string Jornada { get; set; } = "";
    /// <summary>Null = ida y regreso (por jornada); Recogida o Entrega = ruta por horario (varias jornadas).</summary>
    public Trayecto? Trayecto { get; set; }
    /// <summary>Franja de la ruta por horario: entran (recogida) o salen (entrega) del colegio entre estas horas.</summary>
    public TimeOnly? HoraDesde { get; set; }
    public TimeOnly? HoraHasta { get; set; }
    public string? Sector { get; set; }
    public string? Observaciones { get; set; }
    public bool Activo { get; set; } = true;
    /// <summary>Colegios que atiende la ruta (todos de su jornada), en el orden en que se agregaron.</summary>
    public List<RutaColegio> Colegios { get; set; } = [];
    public List<RutaEstudiante> Estudiantes { get; set; } = [];
}

/// <summary>Un colegio de la ruta (una ruta puede llevar estudiantes de varios colegios de la misma jornada).</summary>
public class RutaColegio
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid IdRuta { get; set; }
    public Ruta Ruta { get; set; } = null!;
    public Guid IdColegio { get; set; }
    public Colegio Colegio { get; set; } = null!;
    public int Orden { get; set; }
}

public class RutaEstudiante
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid IdRuta { get; set; }
    public Ruta Ruta { get; set; } = null!;
    public Guid IdEstudiante { get; set; }
    public Estudiante Estudiante { get; set; } = null!;
    public int OrdenRecogida { get; set; }
    public TimeOnly? HoraRecogidaEstimada { get; set; }
    public TimeOnly? HoraLlegadaEstimada { get; set; }
    public bool Activo { get; set; } = true;
}

/// <summary>
/// Quién cubre una ruta y cuándo: vehículo + conductor + monitora entre dos fechas y, opcionalmente, en un horario
/// (p. ej. una semana un equipo y la siguiente otro, o dos equipos el mismo día en horas distintas).
/// </summary>
public class AsignacionRuta : EntidadEmpresa
{
    public Guid IdRuta { get; set; }
    public Ruta Ruta { get; set; } = null!;
    public Guid IdVehiculo { get; set; }
    public Vehiculo Vehiculo { get; set; } = null!;
    public Guid IdConductor { get; set; }
    public Empleado Conductor { get; set; } = null!;
    public Guid? IdMonitora { get; set; }
    public Empleado? Monitora { get; set; }
    public DateOnly FechaInicio { get; set; }
    /// <summary>Null = indefinida.</summary>
    public DateOnly? FechaFin { get; set; }
    /// <summary>Null = ambos trayectos; Recogida o Entrega = solo ese (otro personal puede hacer el otro).</summary>
    public Trayecto? Trayecto { get; set; }
    /// <summary>Horario del turno (ambas o ninguna); null = toda la jornada de la ruta.</summary>
    public TimeOnly? HoraInicio { get; set; }
    public TimeOnly? HoraFin { get; set; }
    public string? Observaciones { get; set; }
    public bool Activo { get; set; } = true;
}

/// <summary>
/// Recorrido de un trayecto en una fecha (lo que el frontend llama <c>Recorrido</c>). Guarda un
/// snapshot de la ruta, el colegio, el vehículo y el personal al iniciar.
/// </summary>
public class ViajeRuta : Entidad
{
    public Guid IdRuta { get; set; }
    public Ruta Ruta { get; set; } = null!;
    public Guid IdAsignacion { get; set; }
    public AsignacionRuta Asignacion { get; set; } = null!;
    public DateOnly FechaViaje { get; set; }
    public Trayecto Trayecto { get; set; }
    public Guid IdConductor { get; set; }
    public Empleado Conductor { get; set; } = null!;
    public Guid? IdMonitora { get; set; }
    public Empleado? Monitora { get; set; }
    public Guid IdVehiculo { get; set; }
    public Vehiculo Vehiculo { get; set; } = null!;
    public DateTime? HoraInicio { get; set; }
    public DateTime? HoraFin { get; set; }
    public EstadoViaje Estado { get; set; } = EstadoViaje.Programado;
    public Guid? IdIniciadoPor { get; set; }
    public Empleado? IniciadoPor { get; set; }

    // Snapshot al iniciar
    public string NombreRuta { get; set; } = "";
    public string Jornada { get; set; } = "";
    public string NombreColegio { get; set; } = "";
    public string? DireccionColegio { get; set; }
    public string DescripcionVehiculo { get; set; } = "";
    public string NombreConductor { get; set; } = "";
    public string? NombreMonitora { get; set; }

    /// <summary>Último cambio del orden de visita.</summary>
    public Guid? IdOrdenActualizadoPor { get; set; }
    public string? NombreOrdenActualizadoPor { get; set; }
    public DateTime? FechaOrdenActualizado { get; set; }

    public string? Observaciones { get; set; }
    /// <summary>Concurrencia optimista (xmin): conductor y monitora editan el mismo recorrido.</summary>
    public uint Version { get; set; }

    public List<ParadaViaje> Paradas { get; set; } = [];
    public List<Evento> Eventos { get; set; } = [];
}

public class ParadaViaje
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid IdViaje { get; set; }
    public ViajeRuta Viaje { get; set; } = null!;
    public Guid IdEstudiante { get; set; }
    public Estudiante Estudiante { get; set; } = null!;
    public int OrdenRecogida { get; set; }
    public EstadoParada Estado { get; set; } = EstadoParada.Pendiente;
    /// <summary>Cuándo subió al vehículo.</summary>
    public DateTime? HoraRecogida { get; set; }
    /// <summary>Cuándo se entregó (colegio en recogida, casa en entrega).</summary>
    public DateTime? HoraEntrega { get; set; }
    /// <summary>Solo si <see cref="Estado"/> es AUSENTE (null = sin motivo).</summary>
    public MotivoAusencia? MotivoAusencia { get; set; }
    public string? FotoUrl { get; set; }
    public string? Notas { get; set; }

    // Snapshot al iniciar
    public string NombreEstudiante { get; set; } = "";
    public string Grado { get; set; } = "";
    public string Direccion { get; set; } = "";
    public string? NombreAcudiente { get; set; }
    public string? TelefonoAcudiente { get; set; }
    /// <summary>Colegio del estudiante al iniciar (la ruta puede tener varios): agrupa las llegadas y las salidas.</summary>
    public Guid? IdColegio { get; set; }
    public string? NombreColegio { get; set; }
    public string? DireccionColegio { get; set; }
    /// <summary>Inhabilitado por falta de pago, pero la empresa eligió recogerlo con una alerta.</summary>
    public bool InhabilitadoPago { get; set; }
}

public class Evento
{
    public long Id { get; set; }
    public Guid IdViaje { get; set; }
    public ViajeRuta Viaje { get; set; } = null!;
    public TipoEvento TipoEvento { get; set; }
    public string? Descripcion { get; set; }
    public Guid? IdUsuario { get; set; }
    public Usuario? Usuario { get; set; }
    public DateTime FechaEvento { get; set; }
}

/// <summary>Posición reportada por el conductor. La tabla más grande: id bigint.</summary>
public class GpsVehiculo
{
    public long IdGps { get; set; }
    public Guid IdVehiculo { get; set; }
    public Vehiculo Vehiculo { get; set; } = null!;
    public Guid IdViaje { get; set; }
    public ViajeRuta Viaje { get; set; } = null!;
    public decimal Latitud { get; set; }
    public decimal Longitud { get; set; }
    /// <summary>km/h.</summary>
    public decimal? Velocidad { get; set; }
    /// <summary>Grados 0–360 (antes <c>direccion</c>).</summary>
    public decimal? Rumbo { get; set; }
    /// <summary>Momento de la lectura en el dispositivo (UTC).</summary>
    public DateTime FechaRegistro { get; set; }
}
