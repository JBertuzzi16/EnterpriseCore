using GenteFit.Persistencia.Entidades;
using GenteFit.Persistencia.Repositorios;
using GenteFit.Web.Models.Admin;
using GenteFit.Web.Servicios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GenteFit.Web.Controllers;

// Intercambio de datos con Odoo: parámetros del lote, conexión con Odoo,
// generación de los ficheros XML, lista de los lotes ya generados
// e importación de los XML que exporta Odoo (intercambio inverso).
[Authorize(Roles = nameof(Rol.ADMIN))]
public class IntercambioController : Controller
{
    private readonly IntercambioOdooServicio _intercambio;
    private readonly ActividadRepositorio _actividades;
    private readonly ILogger<IntercambioController> _log;

    public IntercambioController(
        IntercambioOdooServicio intercambio,
        ActividadRepositorio actividades,
        ILogger<IntercambioController> log)
    {
        _intercambio = intercambio;
        _actividades = actividades;
        _log = log;
    }

    [HttpGet]
    public IActionResult Index()
    {
        return View(CrearModelo(_intercambio.Obtener()));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Guardar([Bind(Prefix = "Configuracion")] ConfiguracionIntercambio configuracion)
    {
        if (!ModelState.IsValid)
            return View(nameof(Index), CrearModelo(configuracion));

        try
        {
            _intercambio.Guardar(configuracion);
            TempData["Exito"] = "Parámetros del intercambio guardados.";
            return RedirectToAction(nameof(Index));
        }
        catch (ArgumentException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "No se pudo guardar la configuración del intercambio en {Ruta}.", _intercambio.RutaFichero);
            ModelState.AddModelError(string.Empty,
                $"No se ha podido guardar el fichero de configuración ({_intercambio.RutaFichero}). " +
                "Comprueba que la carpeta tiene permiso de escritura.");
        }

        return View(nameof(Index), CrearModelo(configuracion));
    }

    // Exporta las actividades a un lote XML nuevo en la carpeta de intercambio.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Generar(string? descripcion)
    {
        try
        {
            ResultadoLote lote = _intercambio.GenerarLote(_actividades, descripcion, DateTime.Now);
            TempData["Exito"] = $"Lote {lote.Codigo} generado con {lote.Registros} actividad(es): {lote.Ruta}";
        }
        catch (ArgumentException ex)
        {
            TempData["Error"] = $"No se ha generado el lote. {ex.Message}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "No se pudo escribir el lote en la carpeta de intercambio.");
            TempData["Error"] = "No se ha podido escribir el lote en la carpeta de intercambio. " +
                                "Comprueba que la carpeta existe y que tiene permiso de escritura.";
        }

        return RedirectToAction(nameof(Index));
    }

    // Carga en GenteFit un XML exportado desde Odoo (carpeta "recibidos").
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult ImportarRecibido(string fichero)
    {
        ResultadoImportacionOdoo resultado;
        try
        {
            resultado = _intercambio.ImportarRecibido(_actividades, fichero, DateTime.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "No se pudo importar {Fichero} desde Odoo.", fichero);
            resultado = new ResultadoImportacionOdoo
            {
                Fichero = fichero,
                Error = "No se ha podido leer la carpeta de recibidos. Comprueba que existe y que tiene permiso de lectura."
            };
        }

        var modelo = CrearModelo(_intercambio.Obtener());
        modelo.Importacion = resultado;
        return View(nameof(Index), modelo);
    }

    // Descarga un lote de la carpeta de intercambio (por si hay que cargarlo a mano en Odoo).
    [HttpGet]
    public IActionResult Descargar(string fichero)
    {
        string? ruta = _intercambio.RutaLote(fichero);
        if (ruta == null)
            return NotFound();

        return PhysicalFile(ruta, "application/xml", Path.GetFileName(ruta));
    }

    private IntercambioViewModel CrearModelo(ConfiguracionIntercambio configuracion)
    {
        int actividades = 0;
        try
        {
            actividades = _actividades.ObtenerTodas().Count;
        }
        catch (Exception ex)
        {
            // Si la base de datos no responde, la pantalla se muestra igualmente.
            _log.LogWarning(ex, "No se pudieron contar las actividades.");
        }

        return new IntercambioViewModel
        {
            Configuracion = configuracion,
            RutaFicheroConfiguracion = _intercambio.RutaFichero,
            SiguienteCodigo = IntercambioOdooServicio.CodigoLote(
                string.IsNullOrWhiteSpace(configuracion.PrefijoLote) ? "GF" : configuracion.PrefijoLote,
                configuracion.SiguienteNumero < 1 ? 1 : configuracion.SiguienteNumero,
                DateTime.Now),
            ActividadesEnBaseDatos = actividades,
            CarpetaExiste = !string.IsNullOrWhiteSpace(configuracion.CarpetaIntercambio) &&
                            Directory.Exists(configuracion.CarpetaIntercambio.Trim()),
            Lotes = _intercambio.ListarLotes(),
            CarpetaRecibidos = _intercambio.CarpetaRecibidos(),
            Recibidos = _intercambio.ListarRecibidos()
        };
    }
}
