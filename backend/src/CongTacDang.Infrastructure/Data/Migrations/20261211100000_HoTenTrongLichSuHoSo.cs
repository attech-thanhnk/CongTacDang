using CongTacDang.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CongTacDang.Infrastructure.Data.Migrations
{
    /// <summary>Lịch sử hồ sơ ghi họ tên người thao tác thay cho tên đăng nhập (các dòng do quản lý kỳ ghi trước đây).</summary>
    [DbContext(typeof(CongTacDangDbContext))]
    [Migration("20261211100000_HoTenTrongLichSuHoSo")]
    public partial class HoTenTrongLichSuHoSo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Chỉ đổi dòng còn ghi đúng tên đăng nhập của chính người thao tác.
            migrationBuilder.Sql("""
                UPDATE evaluation_record_histories h
                SET "ActorName" = p."FullName"
                FROM party_member_profiles p
                WHERE h."ActorId" = p."Id"
                  AND lower(h."ActorName") = lower(p."Username")
                  AND p."FullName" <> '';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
