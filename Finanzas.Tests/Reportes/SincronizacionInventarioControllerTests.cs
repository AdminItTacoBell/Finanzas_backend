using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Finanzas.Api.Controllers;
using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Tests.Reportes;

public sealed class SincronizacionInventarioControllerTests
{
    [Fact]
    public async Task ConservaFiltrosMontosYTotalesDelResumen()
    {
        var conteos = new SincronizacionInventarioConteos(5, 1, 2, 1, 0, 3, 2, 0, 0, 1, 1, 0, 1, 0, 0);
        var inicio = new DateTime(2026, 11, 1);
        var primera = new SincronizacionInventarioFila(inicio, 67, 67, "Tienda 67", conteos)
        {
            MontoBellConnect = 112m,
            MontoSyncProcesado = null,
            FacturasSyncVigentes = 2,
            PayloadsSinMonto = 1,
        };
        var reporte = new Reporte([primera, primera with { Fecha = inicio.AddDays(1), MontoSyncProcesado = 112m }]);
        var controlador = Crear(reporte);
        using var cancelacion = new CancellationTokenSource();

        var resultado = await controlador.Obtener(inicio.AddHours(9), inicio.AddDays(1), [67], cancelacion.Token);

        var respuesta = Assert.IsType<ApiResponse<SincronizacionInventarioResponse>>(
            Assert.IsType<OkObjectResult>(resultado.Result).Value);
        Assert.True(respuesta.Success);
        var datos = Assert.IsType<SincronizacionInventarioResponse>(respuesta.Data);
        Assert.Equal(inicio, datos.FechaInicio);
        Assert.Equal(inicio.AddDays(1), datos.FechaFin);
        Assert.Equal(10, datos.Totales.FacturasBellConnect);
        Assert.Equal(2, datos.Totales.AnuladasBellConnect);
        Assert.Equal(2, datos.Totales.AnulacionesPendientes);
        Assert.Equal(primera, datos.Detalle[0]);
        Assert.Equal(112m, datos.Detalle[1].MontoSyncProcesado);
        var consulta = Assert.Single(reporte.Consultas);
        Assert.Equal(DateOnly.FromDateTime(inicio), consulta.Desde);
        Assert.Equal(DateOnly.FromDateTime(inicio.AddDays(1)), consulta.Hasta);
        Assert.Equal(new[] { 67 }, consulta.Restaurantes);
        Assert.Equal(cancelacion.Token, consulta.Token);
    }

    [Fact]
    public async Task ConservaConsultaSinFiltroYRangoVacio()
    {
        var reporte = new Reporte([]);
        var inicio = new DateTime(2026, 11, 1);

        var resultado = await Crear(reporte).Obtener(inicio, inicio, []);

        var respuesta = Assert.IsType<ApiResponse<SincronizacionInventarioResponse>>(
            Assert.IsType<OkObjectResult>(resultado.Result).Value);
        var datos = Assert.IsType<SincronizacionInventarioResponse>(respuesta.Data);
        Assert.Empty(datos.Detalle);
        Assert.Equal(0, datos.Totales.FacturasBellConnect);
        Assert.Null(Assert.Single(reporte.Consultas).Restaurantes);
    }

    [Fact]
    public async Task RechazaSesionInvalidaYRangosOIdentificadoresInvalidosAntesDeConsultar()
    {
        var reporte = new Reporte([]);
        var fecha = new DateTime(2026, 11, 1);
        var controlador = Crear(reporte);

        Assert.IsType<UnauthorizedObjectResult>((await Crear(reporte, null).Obtener(fecha, fecha)).Result);
        Assert.IsType<BadRequestObjectResult>((await controlador.Obtener()).Result);
        Assert.IsType<BadRequestObjectResult>((await controlador.Obtener(fecha, fecha.AddDays(-1))).Result);
        Assert.IsType<BadRequestObjectResult>((await controlador.Obtener(fecha, DateTime.MaxValue)).Result);
        Assert.IsType<BadRequestObjectResult>((await controlador.Obtener(fecha, fecha, [0])).Result);
        Assert.Empty(reporte.Consultas);
    }

    [Fact]
    public void ConservaRutaGetYPermisoDeInventario()
    {
        var controlador = typeof(SincronizacionInventarioController);
        var ruta = Assert.Single(controlador.GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>());
        var acceso = Assert.Single(controlador.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>());

        Assert.Equal("api/finanzas/reportes/sincronizacion-inventario", ruta.Template);
        Assert.Equal("Bearer", acceso.AuthenticationSchemes);
        Assert.Equal("inventario.reportes.sincronizacion-inventario.ver", acceso.Policy);
        Assert.NotNull(controlador.GetMethod(nameof(SincronizacionInventarioController.Obtener))!
            .GetCustomAttributes(typeof(HttpGetAttribute), false).SingleOrDefault());
    }

    [Fact]
    public void ExponeLaConsultaDeDetalleComoPost()
    {
        var rutas = typeof(SincronizacionInventarioController).GetMethods()
            .SelectMany(metodo => metodo.GetCustomAttributes(typeof(HttpPostAttribute), false).Cast<HttpPostAttribute>());

        Assert.Contains(rutas, ruta => ruta.Template == "detalle");
    }

    [Fact]
    public void ExponeReparacionesYSeguimientoConSusPermisos()
    {
        var acciones = typeof(SincronizacionInventarioController).GetMethods();
        var reparacion = Assert.Single(acciones, metodo => metodo
            .GetCustomAttributes(typeof(HttpPostAttribute), false).Cast<HttpPostAttribute>()
            .Any(ruta => ruta.Template == "reparaciones"));
        var permiso = Assert.Single(reparacion.GetCustomAttributes(typeof(AuthorizeAttribute), false)
            .Cast<AuthorizeAttribute>());
        Assert.Equal("inventario.reportes.sincronizacion-inventario.reparar", permiso.Policy);
        Assert.Contains(acciones.SelectMany(metodo =>
            metodo.GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>()),
            ruta => ruta.Template == "reparaciones/{solicitudId:guid}");
    }

    [Theory]
    [InlineData(67, true)]
    [InlineData(68, false)]
    public async Task DetalleUsaElAlcanceDeInventarioAntesDeLeerFacturas(int restaurante, bool permitido)
    {
        using var http = new HttpClient(new RestaurantesInventario()) { BaseAddress = new Uri("https://erp.example.invalid") };
        var alcance = new ErpRestaurantesAutorizados(new ClienteErp(http));
        var controlador = Crear(new Reporte([]));
        controlador.Request.Headers.Authorization = "Bearer sesion-de-prueba";
        var fecha = new DateTime(2026, 12, 13);
        var consulta = new ConsultaConciliacionInventario(restaurante, fecha, [new("100483218", "F44BD7BA")]);
        var fila = new ConciliacionFacturaDetalle(18464561, 67, "100483218", "F44BD7BA", fecha, fecha, 30m,
            true, false, new string('A', 64), "[]");
        var detalle = new DetalleConsultado(fila);

        var resultado = await controlador.Detalle(consulta, detalle, alcance, default);

        if (!permitido)
        {
            Assert.Equal(403, Assert.IsType<ObjectResult>(resultado.Result).StatusCode);
            Assert.Null(detalle.Consulta);
            return;
        }

        var respuesta = Assert.IsType<ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>>(
            Assert.IsType<OkObjectResult>(resultado.Result).Value);
        Assert.Equal(fila, Assert.Single(respuesta.Data!));
        Assert.Equal(consulta, detalle.Consulta);
    }

    [Fact]
    public async Task RepararYConsultarSeguimientoConservaSolicitudUsuarioYAlcance()
    {
        using var http = new HttpClient(new RestaurantesInventario()) { BaseAddress = new Uri("https://erp.example.invalid") };
        var alcance = new ErpRestaurantesAutorizados(new ClienteErp(http));
        var controlador = Crear(new Reporte([]));
        controlador.Request.Headers.Authorization = "Bearer sesion-de-prueba";
        var solicitud = new ConciliacionRepararRequest(Guid.NewGuid(), "Revisado en conciliación", [new(41, new string('A', 64))]);
        var registro = new ConciliacionReparacionResultado(7, 41, 13, "DESCARGA_VENTA", "ENCOLADO", null);
        var servicio = new DetalleConsultado(null) { Reparaciones = [registro] };

        var duplicada = solicitud with { Facturas = [solicitud.Facturas[0], solicitud.Facturas[0]] };
        Assert.IsType<BadRequestObjectResult>((await controlador.Reparar(duplicada, servicio, alcance, default)).Result);
        Assert.Null(servicio.Reparacion);

        var reparacion = Assert.IsType<ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>>(
            Assert.IsType<OkObjectResult>((await controlador.Reparar(solicitud, servicio, alcance, default)).Result).Value);
        Assert.Equal(registro, Assert.Single(reparacion.Data!));
        Assert.Equal(solicitud, servicio.Reparacion);
        Assert.Equal(7, servicio.Usuario);
        Assert.Equal(new[] { 67 }, servicio.Restaurantes);

        var seguimiento = Assert.IsType<ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>>(
            Assert.IsType<OkObjectResult>((await controlador.Seguimiento(solicitud.SolicitudId, servicio, alcance, default)).Result).Value);
        Assert.Equal(registro, Assert.Single(seguimiento.Data!));
        Assert.Equal(solicitud.SolicitudId, servicio.SolicitudSeguimiento);
        Assert.Equal(new[] { 67 }, servicio.Restaurantes);
    }

    private sealed class RestaurantesInventario : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("/api/finanzas/usuario-restaurante/restaurantes/select?modulo=INVENTARIO",
                request.RequestUri?.PathAndQuery);
            Assert.Equal("Bearer sesion-de-prueba", request.Headers.Authorization?.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { success = true, data = new[] { new { value = 67, label = "Tienda 67" } } })
            });
        }
    }

    private sealed class ClienteErp(HttpClient http) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => http;
    }

    private sealed class DetalleConsultado(ConciliacionFacturaDetalle? fila) : IConciliacionInventarioDetalle
    {
        public ConsultaConciliacionInventario? Consulta { get; private set; }
        public ConciliacionRepararRequest? Reparacion { get; private set; }
        public int Usuario { get; private set; }
        public IReadOnlyCollection<int>? Restaurantes { get; private set; }
        public Guid SolicitudSeguimiento { get; private set; }
        public IReadOnlyList<ConciliacionReparacionResultado> Reparaciones { get; init; } = [];

        public Task<IReadOnlyList<ConciliacionFacturaDetalle>> ConsultarDetalleAsync(
            ConsultaConciliacionInventario consulta, CancellationToken ct)
        {
            Consulta = consulta;
            return Task.FromResult<IReadOnlyList<ConciliacionFacturaDetalle>>(fila is null ? [] : [fila]);
        }

        public Task<IReadOnlyList<ConciliacionReparacionResultado>> RepararAsync(
            ConciliacionRepararRequest solicitud, int idUsuario, IReadOnlyCollection<int> idsPermitidos, CancellationToken ct)
        {
            Reparacion = solicitud;
            Usuario = idUsuario;
            Restaurantes = idsPermitidos;
            return Task.FromResult(Reparaciones);
        }

        public Task<IReadOnlyList<ConciliacionReparacionResultado>> ConsultarReparacionesAsync(
            Guid solicitudId, IReadOnlyCollection<int> idsPermitidos, CancellationToken ct)
        {
            SolicitudSeguimiento = solicitudId;
            Restaurantes = idsPermitidos;
            return Task.FromResult(Reparaciones);
        }
    }

    private static SincronizacionInventarioController Crear(Reporte reporte, string? usuario = "7") => new(reporte)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = usuario is null ? new ClaimsPrincipal() : new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, usuario)], "Pruebas")),
            },
        },
    };

    private sealed class Reporte(IReadOnlyList<SincronizacionInventarioFila> filas) : ISincronizacionInventario
    {
        public List<(DateOnly Desde, DateOnly Hasta, IReadOnlyCollection<int>? Restaurantes, CancellationToken Token)> Consultas { get; } = [];

        public Task<IReadOnlyList<SincronizacionInventarioFila>> ConsultarSincronizacionAsync(
            DateOnly desde, DateOnly hasta, IReadOnlyCollection<int>? idsRestaurante, CancellationToken ct)
        {
            Consultas.Add((desde, hasta, idsRestaurante, ct));
            return Task.FromResult(filas);
        }
    }
}
