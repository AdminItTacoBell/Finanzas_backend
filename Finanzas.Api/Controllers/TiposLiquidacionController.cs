using Finanzas.Application.Catalogos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[Route("api/finanzas/tipos-liquidacion")]
public sealed class TiposLiquidacionController(ICatalogosLiquidaciones catalogos, IAuthorizationService autorizacion)
    : CatalogoLiquidacionesController<TipoLiquidacionItem, TipoLiquidacionCambio>(catalogos, autorizacion)
{
    protected override CatalogoLiquidacion Catalogo => CatalogoLiquidacion.TiposLiquidacion;
    protected override string Permiso => "finanzas.tipos-liquidacion";
    protected override string[] PermisosSelect => [$"{Permiso}.ver", "finanzas.descripciones-liquidacion.ver",
        "finanzas.descripciones-liquidacion.crear", "finanzas.descripciones-liquidacion.editar"];

    protected override TipoLiquidacionItem Mapear(CatalogoRegistro registro) =>
        new(registro.Id, registro.Codigo!, registro.Nombre, registro.Descripcion, registro.RequiereCheque!.Value,
            registro.RequiereReintegro!.Value, registro.Estado);

    protected override CatalogoCambio Mapear(TipoLiquidacionCambio cambio) =>
        new(cambio.Nombre, cambio.Descripcion, cambio.Codigo,
            RequiereCheque: cambio.RequiereCheque, RequiereReintegro: cambio.RequiereReintegro);
}
