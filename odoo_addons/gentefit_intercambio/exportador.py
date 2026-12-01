from io import BytesIO
from pathlib import Path
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

from .lector_xml import leer_actividades


def exportar_actividades(env, ruta):
    modelo = env["gentefit.actividad"].with_context(active_test=False)
    actividades = modelo.search([], order="gentefit_id")

    raiz = ET.Element("gentefit", version="1.0")
    grupo = ET.SubElement(raiz, "actividades")

    for a in actividades:
        nodo = ET.SubElement(grupo, "actividad", id=str(a.gentefit_id))
        ET.SubElement(nodo, "nombre").text = a.name or ""
        ET.SubElement(nodo, "descripcion").text = a.descripcion or ""
        ET.SubElement(nodo, "intensidad").text = a.intensidad or ""
        ET.SubElement(nodo, "duracion").text = str(a.duracion_minutos)
        ET.SubElement(nodo, "activa").text = "true" if a.active else "false"

    ET.indent(raiz)
    xml = ET.tostring(raiz, encoding="utf-8", xml_declaration=True)
    leer_actividades(BytesIO(xml))  # Comprueba el XML antes de guardarlo.

    destino = Path(ruta)
    destino.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=destino.parent) as carpeta:
        temporal = Path(carpeta) / "salida.tmp"
        temporal.write_bytes(xml)
        temporal.replace(destino)

    return len(actividades)
