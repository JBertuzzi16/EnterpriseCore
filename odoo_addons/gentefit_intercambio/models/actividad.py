from odoo import fields, models


class Actividad(models.Model):
    _name = "gentefit.actividad"
    _description = "Actividad de GenteFit"

    gentefit_id = fields.Integer(string="ID en GenteFit", required=True)
    name = fields.Char(string="Nombre", required=True)
    descripcion = fields.Text(string="Descripción")
    intensidad = fields.Selection(
        [("BAJA", "Baja"), ("MEDIA", "Media"), ("ALTA", "Alta")],
        string="Intensidad",
        required=True,
    )
    duracion_minutos = fields.Integer(string="Duración en minutos", required=True)
    active = fields.Boolean(string="Activa", default=True)

    _gentefit_id_unico = models.Constraint(
        "UNIQUE(gentefit_id)",
        "Ya existe una actividad con ese ID de GenteFit.",
    )