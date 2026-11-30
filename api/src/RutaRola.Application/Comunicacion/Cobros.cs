using Microsoft.EntityFrameworkCore;
using RutaRola.Application.Comun;
using RutaRola.Application.Finanzas;
using RutaRola.Domain.Comunicacion;
using RutaRola.Domain.Enums;
using RutaRola.Domain.Finanzas;

namespace RutaRola.Application.Comunicacion;

/// <summary>Resultado de entregar un mensaje al proveedor. <c>Detalle</c> se muestra en el historial de envíos.</summary>
public record ResultadoEnvio(bool Exito, string Detalle, string? IdExterno = null);

/// <summary>Adjunto de un correo (contenido completo).</summary>
public record AdjuntoCorreo(string Nombre, string Tipo, byte[] Contenido);

/// <summary>
/// Mensaje de WhatsApp a enviar. <see cref="Plantilla"/> = nombre de la plantilla aprobada en Meta (con
/// <see cref="Idioma"/>); los <see cref="Parametros"/> son las variables sin llaves (<c>acudiente</c>, <c>mes</c>…) y
/// llenan los parámetros con nombre de la plantilla. <see cref="Texto"/> = el mensaje ya armado (registro y modo simulado).
/// </summary>
public record MensajeSaliente(
    string Telefono, string Texto, string? Plantilla, string? Idioma, IReadOnlyDictionary<string, string> Parametros);

/// <summary>
/// Plantilla aprobada en WhatsApp Manager. <see cref="Compatible"/> = usa parámetros CON NOMBRE y solo variables de
/// RutaRola (<see cref="PlantillasWhatsapp.Variables"/>) en el cuerpo; si no, <see cref="Motivo"/> dice por qué.
/// </summary>
public record PlantillaWhatsappDto(
    string Nombre, string Idioma, string Categoria, string Texto, IReadOnlyList<string> Variables, bool Compatible, string Motivo);

/// <summary><c>Modo</c>: META (plantillas de Meta), SIMULADO (texto libre, no sale del servidor) o DESHABILITADO.</summary>
public record PlantillasWhatsappDisponiblesDto(string Modo, IReadOnlyList<PlantillaWhatsappDto> Plantillas, string Error);

/// <summary>
/// Canal de WhatsApp. <see cref="Habilitado"/> = false: el proceso de cobro no envía por este canal ni deja registro,
/// así que los recordatorios salen cuando se configure. Con <see cref="UsaPlantillas"/> (API de Meta) solo se envían
/// plantillas aprobadas: un mensaje sin <see cref="MensajeSaliente.Plantilla"/> falla con un detalle claro.
/// </summary>
public interface ICanalWhatsapp
{
    bool Habilitado { get; }
    bool UsaPlantillas { get; }
    Task<ResultadoEnvio> EnviarAsync(MensajeSaliente mensaje, CancellationToken ct);
    /// <summary>Plantillas aprobadas de la cuenta (vacío si el canal no usa plantillas).</summary>
    Task<PlantillasWhatsappDisponiblesDto> PlantillasAsync(CancellationToken ct);
}

/// <summary>Canal de correo (SMTP o un servicio de correo). Mismo criterio que <see cref="ICanalWhatsapp"/>.</summary>
public interface ICanalCorreo
{
    bool Habilitado { get; }
    Task<ResultadoEnvio> EnviarAsync(string destinatario, string asunto, string cuerpo, IReadOnlyList<AdjuntoCorreo> adjuntos, CancellationToken ct);
}

/// <summary>
/// Proceso de cobro de la empresa del contexto (lo ejecuta el proceso del servidor): por cada programación
/// activa de una factura vigente, la mensualidad del mes en curso sin recibo se recuerda desde
/// <c>fecha límite − días previos</c> hasta la fecha límite, una vez por canal habilitado y mes (índice único
/// programación + periodo + canal; un fallido no se reintenta: lo avisa la campana). El texto es la
/// plantilla EN USO con las variables de <c>VARIABLES_MENSAJE</c>. Los mensajes de WhatsApp quedan en
/// <c>mensajes_whatsapp</c>.
/// </summary>
public class ServicioCobros(
    IBaseDatos db, ICanalWhatsapp whatsapp, ICanalCorreo correo, TimeProvider reloj, Suscripciones.ServicioSuscripcion suscripcion,
    IContextoUsuario contexto)
{
    public async Task<int> EnviarRecordatoriosAsync(CancellationToken ct = default)
    {
        if (!whatsapp.Habilitado && !correo.Habilitado)
        {
            return 0;
        }
        // Los recordatorios automáticos están incluidos desde el plan Esencial.
        if (!await suscripcion.TieneFuncionAsync(Suscripciones.FuncionPlan.Recordatorios, ct))
        {
            return 0;
        }
        var hoy = Fechas.Hoy(reloj);
        var periodo = Periodos.De(hoy);
        var programaciones = await db.ProgramacionesCobro
            .Include(p => p.Factura).ThenInclude(f => f.Acudiente)
            .Include(p => p.Plantillas).ThenInclude(x => x.Adjuntos).ThenInclude(a => a.Archivo)
            .Where(p => p.Activo && p.Factura.Estado == EstadoFactura.Vigente && p.Factura.PeriodoInicio <= periodo && periodo <= p.Factura.PeriodoFin)
            .ToListAsync(ct);
        var ids = programaciones.Select(p => p.IdFactura).ToList();
        // Pagada = sin saldo ese mes (un abono parcial sigue recibiendo el recordatorio); con retiro ese mes ya no se cobra.
        var pagos = await ReglasCuotas.PagosAsync(db, ids, ct);
        var pagadas = programaciones
            .Where(p => ReglasCuotas.Cuotas(p.Factura, pagos.GetValueOrDefault(p.IdFactura) ?? []).FirstOrDefault(c => c.Periodo == periodo) is not { Pagada: false })
            .Select(p => p.IdFactura).ToHashSet();
        var empresa = await NombreEmpresaAsync(ct);
        var idsProgramaciones = programaciones.Select(p => p.Id).ToList();
        var enviados = (await db.EnviosProgramacion.AsNoTracking()
            .Where(e => idsProgramaciones.Contains(e.IdProgramacion) && e.Periodo == periodo)
            .Select(e => new { e.IdProgramacion, e.Canal }).ToListAsync(ct))
            .Select(e => (e.IdProgramacion, e.Canal)).ToHashSet();

        var total = 0;
        foreach (var p in programaciones)
        {
            var limite = Cobro.FechaLimite(p.Factura, periodo, p.DiaLimitePago);
            if (hoy < limite.AddDays(-p.DiasPrevios) || hoy > limite || pagadas.Contains(p.IdFactura))
            {
                continue;
            }
            var variables = Variables(p.Factura, periodo, limite, empresa);
            if (p.Whatsapp && whatsapp.Habilitado && !enviados.Contains((p.Id, CanalEnvio.Whatsapp)) && EnUso(p, CanalEnvio.Whatsapp) is { } w)
            {
                await EnviarWhatsappAsync(p, periodo, w, variables, ct);
                total++;
            }
            if (p.Email && correo.Habilitado && !enviados.Contains((p.Id, CanalEnvio.Email)) && EnUso(p, CanalEnvio.Email) is { } c)
            {
                await EnviarCorreoAsync(p, periodo, Aplicar(c.Asunto ?? "", variables), Aplicar(c.Cuerpo, variables), c, ct);
                total++;
            }
        }
        return total;
    }

    private static PlantillaMensaje? EnUso(ProgramacionCobro p, CanalEnvio canal) =>
        p.Plantillas.FirstOrDefault(x => x.Canal == canal && x.Estado == EstadoPlantilla.EnUso);

    /// <summary>Nombre que ven los acudientes: el comercial de Documentos PDF o, si no lo hay, el de la empresa.</summary>
    private async Task<string> NombreEmpresaAsync(CancellationToken ct)
    {
        var comercial = await db.FormatosDocumentos.AsNoTracking().Select(f => f.NombreComercial).FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(comercial)) return comercial.Trim();
        return await db.Empresas.AsNoTracking().Where(e => e.Id == contexto.IdEmpresa).Select(e => e.Nombre).FirstOrDefaultAsync(ct) ?? "";
    }

    /// <summary>Variables de <c>VARIABLES_MENSAJE</c> (<c>programacion.ts</c>).</summary>
    public static IReadOnlyDictionary<string, string> Variables(Factura f, DateOnly periodo, DateOnly limite, string empresa = "") => new Dictionary<string, string>
    {
        ["{empresa}"] = empresa,
        ["{acudiente}"] = f.NombreAcudiente,
        ["{estudiante}"] = f.NombreEstudiante,
        ["{factura}"] = f.NumeroFactura,
        ["{mes}"] = Periodos.Nombre(periodo, true),
        ["{valor}"] = Cobro.Pesos(f.ValorMensual),
        ["{fecha_limite}"] = Fechas.Corta(limite),
    };

    public static string Aplicar(string texto, IReadOnlyDictionary<string, string> variables) =>
        variables.Aggregate(texto, (t, v) => t.Replace(v.Key, v.Value, StringComparison.Ordinal));

    private async Task EnviarWhatsappAsync(
        ProgramacionCobro p, DateOnly periodo, PlantillaMensaje plantilla, IReadOnlyDictionary<string, string> variables, CancellationToken ct)
    {
        var telefono = p.Factura.Acudiente.Telefono.Trim();
        var texto = Aplicar(plantilla.Cuerpo, variables);
        var parametros = variables.ToDictionary(v => v.Key.Trim('{', '}'), v => v.Value);
        var resultado = telefono.Length == 0
            ? new ResultadoEnvio(false, "El acudiente no tiene teléfono registrado.")
            : whatsapp.UsaPlantillas && string.IsNullOrWhiteSpace(plantilla.PlantillaMeta)
                ? new ResultadoEnvio(false, "El mensaje en uso no tiene una plantilla aprobada de WhatsApp. Elígela en la programación.")
                : await Intentar(() => whatsapp.EnviarAsync(
                    new MensajeSaliente(telefono, texto, plantilla.PlantillaMeta, plantilla.IdiomaMeta, parametros), ct));
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var registro = new MensajeWhatsapp
        {
            IdAcudiente = p.Factura.IdAcudiente, IdEstudiante = p.Factura.IdEstudiante, Telefono = telefono, Mensaje = texto,
            Estado = resultado.Exito ? EstadoMensaje.Enviado : EstadoMensaje.Fallido, FechaCreacion = ahora,
            FechaEnvio = resultado.Exito ? ahora : null, Respuesta = resultado.Detalle, IdExterno = resultado.IdExterno,
        };
        db.MensajesWhatsapp.Add(registro);
        await GuardarEnvioAsync(p, periodo, CanalEnvio.Whatsapp, telefono, resultado, registro.Id, ct);
    }

    private async Task EnviarCorreoAsync(ProgramacionCobro p, DateOnly periodo, string asunto, string cuerpo, PlantillaMensaje plantilla, CancellationToken ct)
    {
        var destino = (p.Factura.Acudiente.Correo ?? "").Trim();
        var adjuntos = plantilla.Adjuntos.Where(a => a.Archivo.Contenido is not null)
            .Select(a => new AdjuntoCorreo(a.Archivo.Nombre, a.Archivo.TipoArchivo, a.Archivo.Contenido!)).ToList();
        var resultado = destino.Length == 0
            ? new ResultadoEnvio(false, "El acudiente no tiene correo registrado.")
            : await Intentar(() => correo.EnviarAsync(destino, asunto, cuerpo, adjuntos, ct));
        await GuardarEnvioAsync(p, periodo, CanalEnvio.Email, destino, resultado, null, ct);
    }

    /// <summary>Un error del proveedor queda como envío FALLIDO, no detiene el proceso.</summary>
    private static async Task<ResultadoEnvio> Intentar(Func<Task<ResultadoEnvio>> enviar)
    {
        try
        {
            return await enviar();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ResultadoEnvio(false, "El proveedor de mensajes no respondió. Se intentará con el próximo cobro.");
        }
    }

    private async Task GuardarEnvioAsync(
        ProgramacionCobro p, DateOnly periodo, CanalEnvio canal, string destinatario, ResultadoEnvio resultado, Guid? idMensaje, CancellationToken ct)
    {
        p.Envios.Add(new EnvioProgramacion
        {
            IdProgramacion = p.Id, Fecha = reloj.GetUtcNow().UtcDateTime, Canal = canal, Destinatario = destinatario, Periodo = periodo,
            Estado = resultado.Exito ? EstadoEnvio.Enviado : EstadoEnvio.Fallido, Detalle = resultado.Detalle, IdMensajeWhatsapp = idMensaje,
        });
        // Uno por uno: si el proveedor ya entregó el mensaje, el registro no se pierde por un error en otro.
        await db.SaveChangesAsync(ct);
    }
}
