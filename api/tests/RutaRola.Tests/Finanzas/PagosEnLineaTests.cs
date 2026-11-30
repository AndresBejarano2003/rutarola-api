using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RutaRola.Application.Comun;
using RutaRola.Application.Comunicacion;
using RutaRola.Application.Finanzas;
using RutaRola.Application.Suscripciones;
using RutaRola.Domain.Enums;
using RutaRola.Tests.Infraestructura;

namespace RutaRola.Tests.Finanzas;

[Collection(ColeccionBaseDatos.Nombre)]
public class PagosEnLineaTests(BaseDatosPrueba bd)
{
    private const string Llave = "pub_test_valida12345678";
    private const string Integridad = "test_integrity_abcdefgh1234";
    private const string Eventos = "test_events_abcdefgh1234";

    private static object Pasarela(string llave = Llave, string integridad = Integridad, string eventos = Eventos, string estado = "ACTIVO") =>
        new { llavePublica = llave, secretoIntegridad = integridad, secretoEventos = eventos, estado };

    /// <summary>Evento <c>transaction.updated</c> firmado como Wompi (SHA256 de las propiedades + marca + secreto).</summary>
    private static object Evento(string id, string referencia, long centavos, string estado = "APPROVED", string secreto = Eventos)
    {
        const long marca = 1_730_000_000;
        var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{id}{estado}{centavos}{marca}{secreto}")));
        return new
        {
            @event = "transaction.updated",
            data = new
            {
                transaction = new
                {
                    id, amount_in_cents = centavos, reference = referencia, currency = "COP", payment_method_type = "PSE", status = estado,
                },
            },
            environment = "test",
            signature = new { properties = new[] { "transaction.id", "transaction.status", "transaction.amount_in_cents" }, checksum },
            timestamp = marca,
        };
    }

    private Task<HttpResponseMessage> EventoAsync(Guid empresa, object evento) =>
        bd.Api.CreateClient().PostAsJsonAsync($"/api/v1/pagos/wompi/eventos/{empresa}", evento, ClienteApi.Json);

    private async Task<(DatosCatalogos.Admin Admin, FacturaDto Factura, HttpClient Acudiente)> EscenarioAsync()
    {
        var admin = await bd.AdminNuevoAsync();
        var (_, acudiente, estudiante) = await admin.Cliente.CrearEstudianteAsync();
        var factura = await admin.Cliente.CrearAsync<FacturaDto>("facturas", DatosFinanzas.Factura(acudiente.Id, estudiante.Id));
        return (admin, factura, await bd.ClienteDeAsync(acudiente.Usuario, "Clave-123"));
    }

    [Fact]
    public async Task La_empresa_conecta_su_wompi_y_los_secretos_quedan_cifrados_y_nunca_se_devuelven()
    {
        var admin = await bd.AdminNuevoAsync();
        var c = admin.Cliente;
        var inicial = await (await c.GetAsync("/api/v1/configuracion/pagos-en-linea")).LeerAsync<PasarelaPagoDto>();
        Assert.Equal(("", "INACTIVO", true, admin.Empresa.Id), (inicial.LlavePublica, inicial.Estado, inicial.CifradoDisponible, inicial.EmpresaId));

        // Wompi no reconoce la llave, secretos de otro ambiente, o activar sin secretos: 422.
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await c.PutAsJsonAsync("/api/v1/configuracion/pagos-en-linea", Pasarela("pub_test_desconocida123"), ClienteApi.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PutAsJsonAsync("/api/v1/configuracion/pagos-en-linea",
            Pasarela(integridad: "prod_integrity_abcdefgh1234"), ClienteApi.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PutAsJsonAsync("/api/v1/configuracion/pagos-en-linea",
            Pasarela(integridad: "", eventos: ""), ClienteApi.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/v1/configuracion/pagos-en-linea",
            Pasarela(llave: "llave-cualquiera"), ClienteApi.Json)).StatusCode);

        var guardada = await (await c.PutAsJsonAsync("/api/v1/configuracion/pagos-en-linea", Pasarela(), ClienteApi.Json)).LeerAsync<PasarelaPagoDto>();
        Assert.Equal((Llave, "PRUEBAS", true, true, "Transportes de Prueba", "ACTIVO", true),
            (guardada.LlavePublica, guardada.Ambiente, guardada.TieneSecretoIntegridad, guardada.TieneSecretoEventos, guardada.NombreComercio,
             guardada.Estado, guardada.SecretosLegibles));
        var json = await (await c.GetAsync("/api/v1/configuracion/pagos-en-linea")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("abcdefgh1234", json);

        // En la base de datos solo está cifrado.
        await bd.EnScope(async sp =>
        {
            var db = sp.GetRequiredService<IBaseDatos>();
            db.UsarModoSistema();
            var fila = await db.PasarelasPago.SingleAsync(p => p.IdEmpresa == admin.Empresa.Id);
            Assert.StartsWith("v1:", fila.SecretoIntegridad);
            Assert.DoesNotContain("abcdefgh1234", fila.SecretoIntegridad + fila.SecretoEventos);
            Assert.Equal(Integridad, sp.GetRequiredService<CifradoSecretos>().Descifrar(fila.SecretoIntegridad));
            return 0;
        });

        // Secretos vacíos = conservar; inactivar los esconde del portal.
        var inactiva = await (await c.PutAsJsonAsync("/api/v1/configuracion/pagos-en-linea", Pasarela(integridad: "", eventos: "", estado: "INACTIVO"),
            ClienteApi.Json)).LeerAsync<PasarelaPagoDto>();
        Assert.Equal(("INACTIVO", true, true), (inactiva.Estado, inactiva.TieneSecretoIntegridad, inactiva.TieneSecretoEventos));
    }

    [Fact]
    public async Task El_acudiente_paga_en_linea_y_el_evento_de_wompi_crea_el_recibo_una_sola_vez()
    {
        var (admin, factura, acudiente) = await EscenarioAsync();

        // Sin pasarela: el portal no ofrece pagar y el servidor lo rechaza.
        Assert.False((await (await acudiente.GetAsync("/api/v1/portal")).LeerAsync<PortalAcudienteDto>()).PagosEnLinea);
        var pedido = new { facturaId = factura.Id, periodos = new[] { DatosFinanzas.Periodo(-1), DatosFinanzas.Periodo() } };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await acudiente.PostAsJsonAsync("/api/v1/portal/pagos", pedido, ClienteApi.Json)).StatusCode);

        await admin.Cliente.PutAsJsonAsync("/api/v1/configuracion/pagos-en-linea", Pasarela(), ClienteApi.Json);
        Assert.True((await (await acudiente.GetAsync("/api/v1/portal")).LeerAsync<PortalAcudienteDto>()).PagosEnLinea);

        // Un mes ya pagado no se puede pagar otra vez.
        await admin.Cliente.CrearAsync<ReciboDto>("recibos", DatosFinanzas.Recibo(factura.Id, DatosFinanzas.Periodo(-3)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await acudiente.PostAsJsonAsync("/api/v1/portal/pagos",
            new { facturaId = factura.Id, periodos = new[] { DatosFinanzas.Periodo(-3) } }, ClienteApi.Json)).StatusCode);

        var checkout = await (await acudiente.PostAsJsonAsync("/api/v1/portal/pagos", pedido, ClienteApi.Json)).LeerAsync<CheckoutPagoEnLineaDto>();
        Assert.Equal(840_000m, checkout.Valor);
        Assert.StartsWith("https://checkout.wompi.co/p/?public-key=" + Llave, checkout.Url);
        Assert.Contains("amount-in-cents=84000000", checkout.Url);
        Assert.Contains(Uri.EscapeDataString("/#/portal/pagos?pago=" + checkout.Referencia), checkout.Url);

        // Firma con otro secreto: 401 y no se aplica.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await EventoAsync(admin.Empresa.Id, Evento("tx-1", checkout.Referencia, 84_000_000, secreto: "test_events_otro"))).StatusCode);
        // El evento firmado: crea el recibo; repetirlo no crea otro.
        Assert.Equal(HttpStatusCode.OK, (await EventoAsync(admin.Empresa.Id, Evento("tx-1", checkout.Referencia, 84_000_000))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EventoAsync(admin.Empresa.Id, Evento("tx-1", checkout.Referencia, 84_000_000))).StatusCode);

        var recibos = (await (await admin.Cliente.GetAsync($"/api/v1/recibos?facturaId={factura.Id}")).LeerAsync<ListaPaginada<ReciboDto>>()).Items;
        var enLinea = Assert.Single(recibos, r => r.MedioPago == MetodoPago.PagoEnLinea);
        Assert.Equal((840_000m, "tx-1"), (enLinea.Valor, enLinea.Referencia));
        Assert.Equal([DatosFinanzas.Periodo(-1), DatosFinanzas.Periodo()], enLinea.Meses.Select(m => m.Periodo));

        var lista = await (await admin.Cliente.GetAsync("/api/v1/pagos-en-linea")).LeerAsync<ListaPaginada<PagoEnLineaDto>>();
        var pago = Assert.Single(lista.Items);
        Assert.Equal((EstadoPagoEnLinea.Aprobado, enLinea.Numero, "PSE", "PRUEBAS"), (pago.Estado, pago.NumeroRecibo, pago.MetodoPago, pago.Ambiente));

        // El recibo que creó un pago en línea no se elimina (se anula).
        Assert.Equal(HttpStatusCode.Conflict, (await admin.Cliente.DeleteAsync($"/api/v1/recibos/{enLinea.Id}")).StatusCode);

        // Otra empresa no ve los pagos en línea de esta.
        var otra = await bd.AdminNuevoAsync();
        Assert.Empty((await (await otra.Cliente.GetAsync("/api/v1/pagos-en-linea")).LeerAsync<ListaPaginada<PagoEnLineaDto>>()).Items);
        // Y su URL de eventos no aplica referencias ajenas (no tiene pasarela: 401).
        Assert.Equal(HttpStatusCode.Unauthorized, (await EventoAsync(otra.Empresa.Id, Evento("tx-2", checkout.Referencia, 84_000_000))).StatusCode);
    }

    [Fact]
    public async Task Al_volver_de_wompi_se_consulta_la_transaccion_y_un_rechazo_no_crea_recibo()
    {
        var (admin, factura, acudiente) = await EscenarioAsync();
        await admin.Cliente.PutAsJsonAsync("/api/v1/configuracion/pagos-en-linea", Pasarela(), ClienteApi.Json);
        var pedido = new { facturaId = factura.Id, periodos = new[] { DatosFinanzas.Periodo() } };

        var rechazado = await (await acudiente.PostAsJsonAsync("/api/v1/portal/pagos", pedido, ClienteApi.Json)).LeerAsync<CheckoutPagoEnLineaDto>();
        var idRechazo = $"rechazo-{Guid.NewGuid():N}"[..20];
        PasarelaPrueba.Transacciones[idRechazo] = new TransaccionPasarela(idRechazo, rechazado.Referencia, 42_000_000, "COP", "DECLINED", "CARD", null);
        var r1 = await (await acudiente.PostAsJsonAsync($"/api/v1/portal/pagos/{rechazado.Referencia}/verificacion", new { idTransaccion = idRechazo },
            ClienteApi.Json)).LeerAsync<PagoEnLineaDto>();
        Assert.Equal((EstadoPagoEnLinea.Rechazado, (Guid?)null), (r1.Estado, r1.ReciboId));

        var aprobado = await (await acudiente.PostAsJsonAsync("/api/v1/portal/pagos", pedido, ClienteApi.Json)).LeerAsync<CheckoutPagoEnLineaDto>();
        var idOk = $"ok-{Guid.NewGuid():N}"[..20];
        PasarelaPrueba.Transacciones[idOk] = new TransaccionPasarela(idOk, aprobado.Referencia, 42_000_000, "COP", "APPROVED", "NEQUI", null);
        var r2 = await (await acudiente.PostAsJsonAsync($"/api/v1/portal/pagos/{aprobado.Referencia}/verificacion", new { idTransaccion = idOk },
            ClienteApi.Json)).LeerAsync<PagoEnLineaDto>();
        Assert.Equal(EstadoPagoEnLinea.Aprobado, r2.Estado);
        Assert.NotNull(r2.ReciboId);

        // Otro acudiente no consulta pagos ajenos.
        var (_, otro, _) = await admin.Cliente.CrearEstudianteAsync();
        var cliente = await bd.ClienteDeAsync(otro.Usuario, "Clave-123");
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.PostAsJsonAsync($"/api/v1/portal/pagos/{aprobado.Referencia}/verificacion",
            new { idTransaccion = "" }, ClienteApi.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.PostAsJsonAsync("/api/v1/portal/pagos", pedido, ClienteApi.Json)).StatusCode);
    }

    [Fact]
    public async Task Si_el_mes_se_pago_por_otro_lado_se_abona_al_saldo_y_si_no_hay_saldo_queda_sin_aplicar_con_aviso()
    {
        var admin = await bd.AdminNuevoAsync();
        var (_, acudienteDto, estudiante) = await admin.Cliente.CrearEstudianteAsync();
        // Factura de un solo mes.
        var factura = await admin.Cliente.CrearAsync<FacturaDto>("facturas",
            DatosFinanzas.Factura(acudienteDto.Id, estudiante.Id, DatosFinanzas.Periodo(), DatosFinanzas.Periodo()));
        var acudiente = await bd.ClienteDeAsync(acudienteDto.Usuario, "Clave-123");
        await admin.Cliente.PutAsJsonAsync("/api/v1/configuracion/pagos-en-linea", Pasarela(), ClienteApi.Json);
        var checkout = await (await acudiente.PostAsJsonAsync("/api/v1/portal/pagos",
            new { facturaId = factura.Id, periodos = new[] { DatosFinanzas.Periodo() } }, ClienteApi.Json)).LeerAsync<CheckoutPagoEnLineaDto>();

        // Mientras tanto la empresa registró el pago en efectivo.
        await admin.Cliente.CrearAsync<ReciboDto>("recibos", DatosFinanzas.Recibo(factura.Id, DatosFinanzas.Periodo(), medio: "EFECTIVO"));
        Assert.Equal(HttpStatusCode.OK, (await EventoAsync(admin.Empresa.Id, Evento("tx-doble", checkout.Referencia, 42_000_000))).StatusCode);

        var pago = Assert.Single((await (await admin.Cliente.GetAsync("/api/v1/pagos-en-linea?estado=SIN_APLICAR"))
            .LeerAsync<ListaPaginada<PagoEnLineaDto>>()).Items);
        Assert.Equal(EstadoPagoEnLinea.Aprobado, pago.Estado);
        Assert.NotEmpty(pago.Detalle);

        var resumen = await (await admin.Cliente.GetAsync("/api/v1/notificaciones/resumen")).LeerAsync<ResumenNotificacionesDto>();
        var notificaciones = await (await admin.Cliente.GetAsync("/api/v1/notificaciones?tamano=100")).LeerAsync<ListaPaginada<NotificacionDto>>();
        Assert.True(resumen.NoLeidas > 0);
        Assert.Contains(notificaciones.Items, n => n.Titulo.StartsWith("Pago en línea sin aplicar") && n.Nivel == NivelNotificacion.Critica);
    }
}
