using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RutaRola.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class FacturasEsporadicasYMora : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "inhabilitado_pago",
                table: "paradas_viaje",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "esporadica",
                table: "facturas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_servicio_fin",
                table: "facturas",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_servicio_inicio",
                table: "facturas",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "pago_anticipado",
                table: "facturas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "trayecto_servicio",
                table: "facturas",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "inhabilitado_pago",
                table: "paradas_viaje");

            migrationBuilder.DropColumn(
                name: "esporadica",
                table: "facturas");

            migrationBuilder.DropColumn(
                name: "fecha_servicio_fin",
                table: "facturas");

            migrationBuilder.DropColumn(
                name: "fecha_servicio_inicio",
                table: "facturas");

            migrationBuilder.DropColumn(
                name: "pago_anticipado",
                table: "facturas");

            migrationBuilder.DropColumn(
                name: "trayecto_servicio",
                table: "facturas");
        }
    }
}
