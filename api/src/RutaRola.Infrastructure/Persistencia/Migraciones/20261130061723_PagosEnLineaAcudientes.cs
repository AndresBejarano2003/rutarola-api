using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RutaRola.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class PagosEnLineaAcudientes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pagos_en_linea",
                columns: table => new
                {
                    id_pago_en_linea = table.Column<Guid>(type: "uuid", nullable: false),
                    referencia = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    id_factura = table.Column<Guid>(type: "uuid", nullable: false),
                    id_acudiente = table.Column<Guid>(type: "uuid", nullable: false),
                    periodos = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    valor_centavos = table.Column<long>(type: "bigint", nullable: false),
                    estado = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    ambiente = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    id_transaccion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    metodo_pago = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    id_recibo = table.Column<Guid>(type: "uuid", nullable: true),
                    fecha_aplicacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    detalle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    numero_factura = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    nombre_acudiente = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    nombre_estudiante = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    fecha_creacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fecha_actualizacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    id_empresa = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pagos_en_linea", x => x.id_pago_en_linea);
                    table.ForeignKey(
                        name: "fk_pagos_en_linea_acudientes_id_acudiente",
                        column: x => x.id_acudiente,
                        principalTable: "acudientes",
                        principalColumn: "id_acudiente",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pagos_en_linea_empresas_id_empresa",
                        column: x => x.id_empresa,
                        principalTable: "empresas",
                        principalColumn: "id_empresa",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pagos_en_linea_facturas_id_factura",
                        column: x => x.id_factura,
                        principalTable: "facturas",
                        principalColumn: "id_factura",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pagos_en_linea_pagos_id_recibo",
                        column: x => x.id_recibo,
                        principalTable: "pagos",
                        principalColumn: "id_pago",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pasarelas_pago",
                columns: table => new
                {
                    id_pasarela_pago = table.Column<Guid>(type: "uuid", nullable: false),
                    llave_publica = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    secreto_integridad = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    secreto_eventos = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    nombre_comercio = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    activo = table.Column<bool>(type: "boolean", nullable: false),
                    fecha_creacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fecha_actualizacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    id_empresa = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pasarelas_pago", x => x.id_pasarela_pago);
                    table.ForeignKey(
                        name: "fk_pasarelas_pago_empresas_id_empresa",
                        column: x => x.id_empresa,
                        principalTable: "empresas",
                        principalColumn: "id_empresa",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pagos_en_linea_id_acudiente",
                table: "pagos_en_linea",
                column: "id_acudiente");

            migrationBuilder.CreateIndex(
                name: "ix_pagos_en_linea_id_empresa_fecha_creacion",
                table: "pagos_en_linea",
                columns: new[] { "id_empresa", "fecha_creacion" });

            migrationBuilder.CreateIndex(
                name: "ix_pagos_en_linea_id_factura",
                table: "pagos_en_linea",
                column: "id_factura");

            migrationBuilder.CreateIndex(
                name: "ix_pagos_en_linea_id_recibo",
                table: "pagos_en_linea",
                column: "id_recibo");

            migrationBuilder.CreateIndex(
                name: "ix_pagos_en_linea_referencia",
                table: "pagos_en_linea",
                column: "referencia",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pasarelas_pago_id_empresa",
                table: "pasarelas_pago",
                column: "id_empresa",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pagos_en_linea");

            migrationBuilder.DropTable(
                name: "pasarelas_pago");
        }
    }
}
