using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zatyshok.Infrastructure.Migrations
{
    /// <summary>
    /// The reports of the stage «Сповіщення і звітність» (FR-35, FR-36) need two changes of the "reporting" schema:
    /// <list type="number">
    /// <item>v_hotel_occupancy_daily counted the lines of every invoice that was not voided, so the prepaid nights of a
    /// cancelled booking or a no-show became revenue, and lost a service charged on a day without an occupied night
    /// (e.g. on the departure day), because it joined revenue only to the occupied nights. Now revenue comes from the
    /// same stays as the occupied nights (checked in or completed), and a day has a row when it has either.</item>
    /// <item>v_hotel_inventory: the active rooms of every hotel, so that a report counts the available room-nights of
    /// the days without rows too and names the hotels it compares.</item>
    /// </list>
    /// The grants of deploy/sql/roles-and-grants.sql cover the new view (ALTER DEFAULT PRIVILEGES on the schema).
    /// </summary>
    public partial class ReportingStayRevenue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW reporting.v_hotel_occupancy_daily;");
            migrationBuilder.Sql("""
                CREATE VIEW reporting.v_hotel_occupancy_daily AS
                WITH capacity AS (
                    SELECT r."HotelId", count(*) AS rooms_in_inventory
                    FROM rooms."Rooms" AS r
                    WHERE r."IsActive"
                    GROUP BY r."HotelId"
                ),
                stays AS (
                    SELECT b."Id", b."HotelId"
                    FROM bookings."Bookings" AS b
                    WHERE b."Status" IN ('CheckedIn', 'Completed')
                ),
                occupied AS (
                    SELECT s."HotelId", n."Night", count(*) AS rooms_occupied
                    FROM stays AS s
                    JOIN bookings."BookingNights" AS n ON n."BookingId" = s."Id"
                    GROUP BY s."HotelId", n."Night"
                ),
                revenue AS (
                    SELECT s."HotelId", ii."ServiceDate" AS "Night",
                           sum(ii."Amount") FILTER (WHERE ii."Kind" = 'Accommodation') AS room_revenue,
                           sum(ii."Amount") FILTER (WHERE ii."Kind" = 'Service')       AS service_revenue
                    FROM billing."InvoiceItems" AS ii
                    JOIN billing."Invoices" AS i ON i."Id" = ii."InvoiceId" AND i."Status" <> 'Voided'
                    JOIN stays AS s ON s."Id" = i."BookingId"
                    GROUP BY s."HotelId", ii."ServiceDate"
                ),
                days AS (
                    SELECT "HotelId", "Night" FROM occupied
                    UNION
                    SELECT "HotelId", "Night" FROM revenue
                )
                SELECT d."HotelId"                          AS hotel_id,
                       d."Night"                            AS night,
                       COALESCE(c.rooms_in_inventory, 0)    AS rooms_in_inventory,
                       COALESCE(o.rooms_occupied, 0)        AS rooms_occupied,
                       round(100.0 * COALESCE(o.rooms_occupied, 0) / NULLIF(c.rooms_in_inventory, 0), 2) AS occupancy_pct,
                       COALESCE(rv.room_revenue, 0)         AS room_revenue,
                       COALESCE(rv.service_revenue, 0)      AS service_revenue
                FROM days AS d
                LEFT JOIN capacity AS c ON c."HotelId" = d."HotelId"
                LEFT JOIN occupied AS o ON o."HotelId" = d."HotelId" AND o."Night" = d."Night"
                LEFT JOIN revenue AS rv ON rv."HotelId" = d."HotelId" AND rv."Night" = d."Night";
                """);

            // Rooms out of order count too (FR-35, assumption): the denominator is every active room.
            migrationBuilder.Sql("""
                CREATE VIEW reporting.v_hotel_inventory AS
                SELECT h."Id"       AS hotel_id,
                       h."Name"     AS hotel_name,
                       h."IsActive" AS is_active,
                       count(r."Id") FILTER (WHERE r."IsActive") AS rooms_in_inventory
                FROM rooms."Hotels" AS h
                LEFT JOIN rooms."Rooms" AS r ON r."HotelId" = h."Id"
                GROUP BY h."Id", h."Name", h."IsActive";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW reporting.v_hotel_inventory;");
            migrationBuilder.Sql("DROP VIEW reporting.v_hotel_occupancy_daily;");

            // The definition of ReportingViewsAndAuditGuard (listing 12.4).
            migrationBuilder.Sql("""
                CREATE VIEW reporting.v_hotel_occupancy_daily AS
                WITH capacity AS (
                    SELECT r."HotelId", count(*) AS rooms_in_inventory
                    FROM rooms."Rooms" AS r
                    WHERE r."IsActive"
                    GROUP BY r."HotelId"
                ),
                occupied AS (
                    SELECT b."HotelId", n."Night", count(*) AS rooms_occupied
                    FROM bookings."Bookings" AS b
                    JOIN bookings."BookingNights" AS n ON n."BookingId" = b."Id"
                    WHERE b."Status" IN ('CheckedIn', 'Completed')
                    GROUP BY b."HotelId", n."Night"
                ),
                revenue AS (
                    SELECT b."HotelId", ii."ServiceDate" AS "Night",
                           sum(ii."Amount") FILTER (WHERE ii."Kind" = 'Accommodation') AS room_revenue,
                           sum(ii."Amount") FILTER (WHERE ii."Kind" = 'Service')       AS service_revenue
                    FROM billing."InvoiceItems" AS ii
                    JOIN billing."Invoices"  AS i ON i."Id" = ii."InvoiceId" AND i."Status" <> 'Voided'
                    JOIN bookings."Bookings" AS b ON b."Id" = i."BookingId"
                    GROUP BY b."HotelId", ii."ServiceDate"
                )
                SELECT o."HotelId"                     AS hotel_id,
                       o."Night"                       AS night,
                       c.rooms_in_inventory,
                       o.rooms_occupied,
                       round(100.0 * o.rooms_occupied / NULLIF(c.rooms_in_inventory, 0), 2) AS occupancy_pct,
                       COALESCE(rv.room_revenue, 0)    AS room_revenue,
                       COALESCE(rv.service_revenue, 0) AS service_revenue
                FROM occupied AS o
                JOIN capacity AS c ON c."HotelId" = o."HotelId"
                LEFT JOIN revenue AS rv ON rv."HotelId" = o."HotelId" AND rv."Night" = o."Night";
                """);
        }
    }
}
