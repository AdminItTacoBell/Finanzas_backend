using System.Net;
using System.Net.Http.Json;
using Finanzas.Api.Controllers;
using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Finanzas.Tests.Reportes;

public sealed class FacturasPosControllerTests
{
    [Fact]
    public async Task CatalogoLimitaLaConsultaALasTiendasDelUsuarioYConservaLasExclusiones()
    {
        using var handler = new RespuestasErp(HttpStatusCode.OK);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://erp.example.invalid/") };
        var facturas = new FacturasConsultadas();
        var controlador = Crear(http, facturas);

        var resultado = await controlador.Catalogo(new FiltrosFacturasPos
        {
            IdPais = 2,
            IdsRestaurante = [20, 30],
            IdsRestauranteExcluidos = [30],
            IdsPuntoVentaExcluidos = [1],
            IdsTipoPagoExcluidos = [2],
            SearchTerm = " 125 ",
        }, default);

        Assert.IsType<OkObjectResult>(resultado.Result);
        var consulta = Assert.IsType<ConsultaFacturasPos>(facturas.Pagina);
        Assert.Equal(new[] { 20 }, consulta.IdsRestaurante);
        Assert.Equal(new[] { 2 }, consulta.IdsPuntoVenta);
        Assert.Equal(new[] { 1 }, consulta.IdsTipoPago);
        Assert.Equal(125L, consulta.NumeroFactura);
        Assert.Equal(125m, consulta.MontoBusqueda);
    }

    [Fact]
    public async Task FalloAlConsultarAlcanceImpideLeerFacturas()
    {
        using var handler = new RespuestasErp(HttpStatusCode.ServiceUnavailable);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://erp.example.invalid/") };
        var facturas = new FacturasConsultadas();
        var controlador = Crear(http, facturas);

        await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() =>
            controlador.Catalogo(new FiltrosFacturasPos { IdPais = 2 }, default));
        Assert.Null(facturas.Pagina);
    }

    private static FacturasPosController Crear(HttpClient http, IFacturasPos facturas)
    {
        var clientes = new ClienteErp(http);
        var contexto = new DefaultHttpContext();
        contexto.Request.Headers.Authorization = "Bearer sesion-de-prueba";
        return new FacturasPosController(facturas, new ErpRestaurantesAutorizados(clientes),
            new ErpInternalApiClient(clientes, NullLogger<ErpInternalApiClient>.Instance))
        {
            ControllerContext = new ControllerContext { HttpContext = contexto },
        };
    }

    private sealed class ClienteErp(HttpClient http) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => http;
    }

    private sealed class RespuestasErp(HttpStatusCode estadoAlcance) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.AbsolutePath == "/api/finanzas/usuario-restaurante/restaurantes/select")
            {
                Assert.Equal("Bearer sesion-de-prueba", request.Headers.Authorization?.ToString());
                Assert.Equal("?modulo=FINANZAS&idPais=2", request.RequestUri.Query);
                return Responder(estadoAlcance, new[] { new { value = 20 } });
            }

            return request.RequestUri?.AbsolutePath switch
            {
                "/api/internal/finanzas/referencias/voucher" =>
                    Responder(HttpStatusCode.OK, new { puntosVenta = new[] { new { idPuntoVenta = 1, idRestaurante = 20 },
                        new { idPuntoVenta = 2, idRestaurante = 20 }, new { idPuntoVenta = 3, idRestaurante = 30 } } }),
                "/api/internal/finanzas/referencias/ventas-efectivo" =>
                    Responder(HttpStatusCode.OK, new { tiposPago = new[] { new { idTipoPago = 1, nombre = "Visa", estado = 1 },
                        new { idTipoPago = 2, nombre = "Efectivo", estado = 1 }, new { idTipoPago = 3, nombre = "Inactivo", estado = 0 } } }),
                _ => throw new InvalidOperationException("Ruta no esperada."),
            };
        }

        private static Task<HttpResponseMessage> Responder(HttpStatusCode status, object data) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = JsonContent.Create(new { success = true, data }) });
    }

    private sealed class FacturasConsultadas : IFacturasPos
    {
        public ConsultaFacturasPos? Pagina { get; private set; }

        public Task<PaginaFacturasPos> ObtenerPaginaAsync(ConsultaFacturasPos consulta, CancellationToken ct)
        {
            Pagina = consulta;
            return Task.FromResult(new PaginaFacturasPos([], consulta.Page, consulta.PageSize, 0, 1));
        }

        public Task<FacturaResponse?> ObtenerEncabezadoAsync(ConsultaFacturaPos consulta, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<FacturaDetalleResponse>> ObtenerDetalleAsync(ConsultaFacturaPos consulta, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<FacturaPagoResponse>> ObtenerPagosAsync(ConsultaFacturaPos consulta, CancellationToken ct) => throw new NotSupportedException();
    }
}
