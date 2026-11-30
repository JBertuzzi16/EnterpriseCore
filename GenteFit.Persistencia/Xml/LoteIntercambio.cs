using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace GenteFit.Persistencia.Xml;

/// <summary>
/// Datos que identifican un fichero (lote) de intercambio entre GenteFit y Odoo.
/// Se escriben como atributos de la etiqueta raíz &lt;gentefit&gt;, por ejemplo:
/// &lt;gentefit version="1.0" lote="GF-2026-001" fecha="2026-12-01T10:30:00" origen="GenteFit"
///           destino="Odoo" tipo="actividades" modelo="gentefit.actividad" registros="12"&gt;
/// Los XML antiguos sin estos atributos siguen siendo válidos.
/// </summary>
public class LoteIntercambio
{
    public const string FormatoFecha = "yyyy-MM-dd'T'HH:mm:ss";

    /// <summary>Código único del lote, por ejemplo GF-2026-001.</summary>
    public string Codigo { get; init; } = "";

    public string? Descripcion { get; init; }

    public DateTime Fecha { get; init; } = DateTime.Now;

    public string Origen { get; init; } = "GenteFit";

    public string Destino { get; init; } = "Odoo";

    /// <summary>Qué datos lleva el fichero (por ahora, "actividades").</summary>
    public string Tipo { get; init; } = "actividades";

    /// <summary>Modelo de Odoo donde se cargan los registros (lo usa el módulo Python).</summary>
    public string? ModeloOdoo { get; init; }

    /// <summary>Número de registros del fichero. Lo rellena el exportador al escribir.</summary>
    public int Registros { get; init; }

    /// <summary>Añade los atributos del lote a la etiqueta raíz del documento.</summary>
    public void Escribir(XElement raiz, int registros)
    {
        ArgumentNullException.ThrowIfNull(raiz);

        if (string.IsNullOrWhiteSpace(Codigo))
            throw new ArgumentException("El lote debe tener un código.");

        raiz.SetAttributeValue("lote", Codigo.Trim());
        raiz.SetAttributeValue("fecha", Fecha.ToString(FormatoFecha, CultureInfo.InvariantCulture));
        raiz.SetAttributeValue("origen", Origen);
        raiz.SetAttributeValue("destino", Destino);
        raiz.SetAttributeValue("tipo", Tipo);
        if (!string.IsNullOrWhiteSpace(ModeloOdoo))
            raiz.SetAttributeValue("modelo", ModeloOdoo.Trim());
        raiz.SetAttributeValue("registros", registros);
        if (!string.IsNullOrWhiteSpace(Descripcion))
            raiz.SetAttributeValue("descripcion", Descripcion.Trim());
    }

    /// <summary>
    /// Lee solo la etiqueta raíz de un fichero de intercambio (sin cargar todo el documento).
    /// Devuelve null si el fichero no existe, no es XML o no lleva código de lote.
    /// </summary>
    public static LoteIntercambio? Leer(string ruta)
    {
        if (string.IsNullOrWhiteSpace(ruta) || !File.Exists(ruta))
            return null;

        try
        {
            using var lector = XmlReader.Create(ruta, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                IgnoreComments = true
            });

            if (lector.MoveToContent() != XmlNodeType.Element)
                return null;

            string? codigo = lector.GetAttribute("lote");
            if (string.IsNullOrWhiteSpace(codigo))
                return null;

            return new LoteIntercambio
            {
                Codigo = codigo,
                Descripcion = lector.GetAttribute("descripcion"),
                Fecha = DateTime.TryParseExact(lector.GetAttribute("fecha"), FormatoFecha,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime fecha)
                    ? fecha
                    : File.GetLastWriteTime(ruta),
                Origen = lector.GetAttribute("origen") ?? "",
                Destino = lector.GetAttribute("destino") ?? "",
                Tipo = lector.GetAttribute("tipo") ?? "",
                ModeloOdoo = lector.GetAttribute("modelo"),
                Registros = int.TryParse(lector.GetAttribute("registros"), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int registros) ? registros : 0
            };
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
