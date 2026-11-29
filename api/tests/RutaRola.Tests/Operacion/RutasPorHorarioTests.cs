using System.Net;
using System.Net.Http.Json;
using RutaRola.Application.Comun;
using RutaRola.Application.Operacion;
using RutaRola.Application.Personas;
using RutaRola.Domain.Enums;
using RutaRola.Tests.Infraestructura;

namespace RutaRola.Tests.Operacion;

/// <summary>Rutas de recogida o entrega por franja horaria (varias jornadas) y asignaciones por trayecto.</summary>
[Collection(ColeccionBaseDatos.Nombre)]
public class RutasPorHorarioTests(BaseDatosPrueba bd)
{
    /// <summary>Mañana entra 06:30 y sale 12:00; Única entra 06:30 y sale 15:00; Tarde entra 12:30 y sale 18:00.</summary>
    private static object ColegioTresJornadas() => DatosCatalogos.Colegio(cursos: [
        new { grado = "1°", jornada = "Mañana", horaEntrada = "06:30", horaSalida = "12:00", estado = "ACTIVO" },
        new { grado = "1°", jornada = "Única", horaEntrada = "06:30", horaSalida = "15:00", estado = "ACTIVO" },
        new { grado = "1°", jornada = "Tarde", horaEntrada = "12:30", horaSalida = "18:00", estado = "ACTIVO" }]);

    private static async Task<EstudianteDto> EstudianteAsync(HttpClient c, Guid acudiente, Guid colegio, string jornada, string nombre)
    {
        var datos = DatosCatalogos.Estudiante(acudiente, colegio, primerNombre: nombre);
        datos["jornada"] = jornada;
        return await c.CrearAsync<EstudianteDto>("estudiantes", datos);
    }

    [Fact]
    public async Task La_ruta_de_recogida_lleva_estudiantes_de_varias_jornadas_que_entran_en_su_franja()
    {
        var admin = await bd.AdminNuevoAsync();
        var c = admin.Cliente;
        var colegio = await c.CrearAsync<ColegioDto>("colegios", ColegioTresJornadas());
        var acudiente = await c.CrearAcudienteAsync();
        var manana = await EstudianteAsync(c, acudiente.Id, colegio.Id, "Mañana", "Ana");
        var unica = await EstudianteAsync(c, acudiente.Id, colegio.Id, "Única", "Luis");
        var tarde = await EstudianteAsync(c, acudiente.Id, colegio.Id, "Tarde", "Sara");

        // Opciones para armar la ruta: solo quienes entran entre 06:00 y 07:00, de cualquier jornada.
        var opciones = await (await c.GetAsync(
            $"/api/v1/estudiantes/opciones?colegioId={colegio.Id}&estado=ACTIVO&trayecto=RECOGIDA&horaDesde=06:00&horaHasta=07:00")).LeerAsync<List<Opcion>>();
        Assert.Equal([manana.Id, unica.Id], opciones.Select(o => o.Id).Order());
        Assert.Single(await (await c.GetAsync("/api/v1/colegios/opciones?trayecto=ENTREGA&horaDesde=17:00&horaHasta=18:00")).LeerAsync<List<Opcion>>());
        Assert.Empty(await (await c.GetAsync("/api/v1/colegios/opciones?trayecto=ENTREGA&horaDesde=16:00&horaHasta=17:00")).LeerAsync<List<Opcion>>());

        var recogida = await c.CrearAsync<RutaDto>("rutas",
            DatosOperacion.Ruta(colegio.Id, [manana.Id, unica.Id], jornada: "", trayecto: "RECOGIDA", horaDesde: "06:00", horaHasta: "07:00"));
        Assert.Equal("RECOGIDA", recogida.Trayecto);
        Assert.Equal("06:00", recogida.HoraDesde);
        Assert.Equal("", recogida.Jornada);
        // Sin jornada, la ruta aparece al filtrar por cualquier jornada.
        Assert.Single((await (await c.GetAsync("/api/v1/rutas?jornada=Tarde")).LeerAsync<ListaPaginada<RutaDto>>()).Items);

        var fuera = await c.PostAsJsonAsync("/api/v1/rutas",
            DatosOperacion.Ruta(colegio.Id, [tarde.Id], jornada: "", trayecto: "RECOGIDA", horaDesde: "06:00", horaHasta: "07:00"), ClienteApi.Json);
        Assert.Equal($"Estos estudiantes no entran al colegio entre 06:00 y 07:00: {tarde.PrimerNombre} {tarde.PrimerApellido} (Tarde).",
            await fuera.MensajeErrorAsync(HttpStatusCode.UnprocessableEntity));

        // Las entregas son otra ruta: el de la Mañana sale a las 12:00 y el de la Única a las 15:00.
        var entrega = await c.CrearAsync<RutaDto>("rutas",
            DatosOperacion.Ruta(colegio.Id, [manana.Id], jornada: "", trayecto: "ENTREGA", horaDesde: "11:30", horaHasta: "12:30"));
        Assert.Equal("ENTREGA", entrega.Trayecto);
        // Pero no puede estar en dos recogidas activas, ni en una de ida y regreso.
        var dosRecogidas = await c.PostAsJsonAsync("/api/v1/rutas",
            DatosOperacion.Ruta(colegio.Id, [unica.Id], jornada: "", trayecto: "RECOGIDA", horaDesde: "06:00", horaHasta: "06:45"), ClienteApi.Json);
        Assert.Contains("que hace el mismo trayecto", await dosRecogidas.MensajeErrorAsync(HttpStatusCode.UnprocessableEntity));
        var idaYRegreso = await c.PostAsJsonAsync("/api/v1/rutas", DatosOperacion.Ruta(colegio.Id, [manana.Id]), ClienteApi.Json);
        Assert.Contains("que hace el mismo trayecto", await idaYRegreso.MensajeErrorAsync(HttpStatusCode.UnprocessableEntity));

        // La franja es obligatoria en una ruta por horario.
        var sinFranja = await c.PostAsJsonAsync("/api/v1/rutas",
            DatosOperacion.Ruta(colegio.Id, [], jornada: "", trayecto: "ENTREGA"), ClienteApi.Json);
        Assert.Equal(HttpStatusCode.BadRequest, sinFranja.StatusCode);
    }

    [Fact]
    public async Task La_entrega_de_una_ruta_por_horario_sigue_su_orden_y_trae_a_quien_no_asistio()
    {
        var admin = await bd.AdminNuevoAsync();
        var c = admin.Cliente;
        var colegio = await c.CrearAsync<ColegioDto>("colegios", ColegioTresJornadas());
        var acudiente = await c.CrearAcudienteAsync();
        var a = await EstudianteAsync(c, acudiente.Id, colegio.Id, "Mañana", "Ana");
        var b = await EstudianteAsync(c, acudiente.Id, colegio.Id, "Mañana", "Beto");
        var recogida = await c.CrearAsync<RutaDto>("rutas",
            DatosOperacion.Ruta(colegio.Id, [a.Id, b.Id], jornada: "", trayecto: "RECOGIDA", horaDesde: "06:00", horaHasta: "07:00"));
        var entrega = await c.CrearAsync<RutaDto>("rutas",
            DatosOperacion.Ruta(colegio.Id, [a.Id, b.Id], jornada: "", trayecto: "ENTREGA", horaDesde: "11:00", horaHasta: "13:00"));
        var vehiculo = await c.CrearAsync<VehiculoDto>("vehiculos", DatosCatalogos.Vehiculo(DatosOperacion.Placa(), "1"));
        var usuario = ClienteApi.Unico("cond");
        var conductor = await c.CrearAsync<EmpleadoDto>("empleados", DatosCatalogos.Empleado(usuario));
        // El mismo vehículo y conductor hacen las dos: recogida y entrega no se cruzan aunque no tengan horario propio.
        var asigRecogida = await c.CrearAsync<AsignacionDto>("asignaciones", DatosOperacion.Asignacion(recogida.Id, vehiculo.Id, conductor.Id, null));
        var asigEntrega = await c.CrearAsync<AsignacionDto>("asignaciones",
            DatosOperacion.Asignacion(entrega.Id, vehiculo.Id, conductor.Id, null, trayecto: "AMBOS"));
        Assert.Equal("RECOGIDA", asigRecogida.Trayecto);
        Assert.Equal("ENTREGA", asigEntrega.Trayecto); // toma el de la ruta
        Assert.Equal(new TimeOnly(11, 0), asigEntrega.HoraInicio); // y su franja
        var cliente = await bd.ClienteDeAsync(usuario, "Clave-123");

        var delDia = await (await cliente.GetAsync("/api/v1/recorridos/del-dia")).LeerAsync<List<RutaAsignadaDto>>();
        Assert.Equal([Trayecto.Recogida], delDia.Single(r => r.AsignacionId == asigRecogida.Id).Trayectos);
        Assert.Equal("Recogida 06:00–07:00", delDia.Single(r => r.AsignacionId == asigRecogida.Id).Descripcion);
        var noCubre = await cliente.IniciarAsync(asigRecogida.Id, "ENTREGA");
        Assert.Contains("es solo de recogida", await noCubre.MensajeErrorAsync(HttpStatusCode.UnprocessableEntity));

        var viaje = await (await cliente.IniciarAsync(asigRecogida.Id)).LeerAsync<RecorridoDto>(HttpStatusCode.Created);
        var marcado = await (await cliente.PatchAsJsonAsync($"/api/v1/recorridos/{viaje.Id}/paradas",
            new { estudianteIds = new[] { b.Id }, estado = "AUSENTE", motivoAusencia = "NO_ASISTE" }, ClienteApi.Json)).LeerAsync<RecorridoDto>();
        await cliente.MarcarAsync(marcado.Id, "A_BORDO", a.Id);
        await cliente.MarcarAsync(marcado.Id, "ENTREGADO", a.Id);
        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync($"/api/v1/recorridos/{viaje.Id}/finalizar", new { observaciones = "" }, ClienteApi.Json)).StatusCode);

        var deEntrega = await (await cliente.IniciarAsync(asigEntrega.Id, "ENTREGA")).LeerAsync<RecorridoDto>(HttpStatusCode.Created);
        // Orden de la ruta de entrega tal cual (no al revés) y quien no asistió en la otra ruta llega como ausente.
        Assert.Equal([a.Id, b.Id], deEntrega.Paradas.Select(p => p.EstudianteId));
        Assert.Equal(EstadoParada.Ausente, deEntrega.Paradas.Single(p => p.EstudianteId == b.Id).Estado);
    }

    [Fact]
    public async Task Una_ruta_de_ida_y_regreso_puede_tener_otro_personal_en_la_entrega_pero_no_dos_iguales()
    {
        var e = await bd.EscenarioAsync(conMonitora: false);
        var c = e.Admin.Cliente;
        // La del escenario cubre los dos trayectos: se cambia a solo recogida.
        var sinHorario = DatosOperacion.Asignacion(e.Ruta.Id, e.Vehiculo.Id, e.Conductor.Id, null, trayecto: "RECOGIDA");
        Assert.Equal("Indica el horario de la recogida (hora de inicio y de fin).",
            await (await c.PutAsJsonAsync($"/api/v1/asignaciones/{e.Asignacion.Id}", sinHorario, ClienteApi.Json)).MensajeErrorAsync(HttpStatusCode.UnprocessableEntity));
        var soloRecogida = DatosOperacion.Asignacion(e.Ruta.Id, e.Vehiculo.Id, e.Conductor.Id, null, trayecto: "RECOGIDA", horaInicio: "06:00", horaFin: "08:00");
        var editada = await (await c.PutAsJsonAsync($"/api/v1/asignaciones/{e.Asignacion.Id}", soloRecogida, ClienteApi.Json)).LeerAsync<AsignacionDto>();
        Assert.Equal("RECOGIDA", editada.Trayecto);

        // Clonarla tal cual choca.
        var igual = await c.PostAsJsonAsync("/api/v1/asignaciones", soloRecogida, ClienteApi.Json);
        Assert.Contains("(recogida) que se cruza", await igual.MensajeErrorAsync(HttpStatusCode.Conflict));

        // Otro vehículo y conductor para la entrega.
        var vehiculo = await c.CrearAsync<VehiculoDto>("vehiculos", DatosCatalogos.Vehiculo(DatosOperacion.Placa(), "2"));
        var usuario = ClienteApi.Unico("cond");
        var otro = await c.CrearAsync<EmpleadoDto>("empleados", DatosCatalogos.Empleado(usuario));
        var entrega = await c.CrearAsync<AsignacionDto>("asignaciones",
            DatosOperacion.Asignacion(e.Ruta.Id, vehiculo.Id, otro.Id, null, trayecto: "ENTREGA", horaInicio: "12:00", horaFin: "14:00"));

        var cliente = await bd.ClienteDeAsync(usuario, "Clave-123");
        var ruta = Assert.Single(await (await cliente.GetAsync("/api/v1/recorridos/del-dia")).LeerAsync<List<RutaAsignadaDto>>());
        Assert.Equal([Trayecto.Entrega], ruta.Trayectos);
        var deEntrega = await (await cliente.IniciarAsync(entrega.Id, "ENTREGA")).LeerAsync<RecorridoDto>(HttpStatusCode.Created);
        // La entrega de una ruta de ida y regreso sigue al revés.
        Assert.Equal(e.Estudiantes.Select(x => x.Id).Reverse(), deEntrega.Paradas.Select(p => p.EstudianteId));
        Assert.Contains("es solo de recogida", await (await e.ClienteConductor.IniciarAsync(e.Asignacion.Id, "ENTREGA"))
            .MensajeErrorAsync(HttpStatusCode.UnprocessableEntity));
    }
}
