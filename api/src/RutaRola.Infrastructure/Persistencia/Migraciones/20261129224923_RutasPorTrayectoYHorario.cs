using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RutaRola.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class RutasPorTrayectoYHorario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<TimeOnly>(
                name: "hora_desde",
                table: "rutas",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "hora_hasta",
                table: "rutas",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "trayecto",
                table: "rutas",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "trayecto",
                table: "asignaciones_ruta",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "hora_desde",
                table: "rutas");

            migrationBuilder.DropColumn(
                name: "hora_hasta",
                table: "rutas");

            migrationBuilder.DropColumn(
                name: "trayecto",
                table: "rutas");

            migrationBuilder.DropColumn(
                name: "trayecto",
                table: "asignaciones_ruta");
        }
    }
}
