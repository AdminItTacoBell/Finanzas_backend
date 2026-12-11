using Finanzas.Application.Catalogos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[Route("api/finanzas/descripciones-liquidacion")]
public sealed class DescripcionesLiquidacionController(ICatalogosLiquidaciones catalogos, IAuthorizationService autorizacion)
    : CatalogoLiquidacionesController<DescripcionLiquidacionItem, DescripcionLiquidacionCambio>(catalogos, autorizacion)
{
    protected override CatalogoLiquidacion Catalogo => CatalogoLiquidacion.Descripciones;
    protected override string Permiso => "finanzas.descripciones-liquidacion";

    protected override DescripcionLiquidacionItem Mapear(CatalogoRegistro registro) =>
        new(registro.Id, registro.IdTipoLiquidacion!.Value, registro.Nombre, registro.Descripcion, registro.Estado);

    protected override CatalogoCambio Mapear(DescripcionLiquidacionCambio cambio) =>
        new(cambio.Nombre, cambio.Descripcion, IdTipoLiquidacion: cambio.IdTipoLiquidacion);
}
