using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

public partial class ReplaceBioclimaticMapLayers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
                UPDATE dbo.MapLayer
                SET Name = CASE Name
                        WHEN N'Bioseksjoner' THEN N'Bioseksjoner2026'
                        WHEN N'Biosoner' THEN N'Biosoner2026'
                    END,
                    Url = N'https://wms.artsdatabanken.no/?map=lkm_2026',
                    Layers = CASE Name
                        WHEN N'Bioseksjoner' THEN N'Bioklimatiske_seksjoner'
                        WHEN N'Biosoner' THEN N'Bioklimatiske_soner'
                    END
                WHERE Name IN (N'Bioseksjoner', N'Biosoner');

                UPDATE dbo.MapLayer
                SET SortOrder = 70
                WHERE Name = N'MaritimeGrenser';

                IF NOT EXISTS (SELECT 1 FROM dbo.MapLayer WHERE Name = N'Bioregioner2026')
                BEGIN
                    INSERT INTO dbo.MapLayer
                        (Name, SortOrder, Type, Url, Layers, Format, Version, Attribution,
                         MinScaleDenominator, MaxScaleDenominator, UseSingleImage,
                         RetryAfterSeconds, Opacity, CreatedAt, UpdatedAt, IsDeleted)
                    VALUES
                        (N'Bioregioner2026', 60, N'WMS',
                         N'https://wms.artsdatabanken.no/?map=lkm_2026',
                         N'Bioklimatiske_regioner', N'image/png', N'1.3.0', N'Artsdatabanken',
                         NULL, NULL, 0, 0, 0.5, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
                END;
                """);
            }

            /// <inheritdoc />
            protected override void Down(MigrationBuilder migrationBuilder)
            {
            migrationBuilder.Sql("""
                DELETE FROM dbo.MapLayer
                WHERE Name = N'Bioregioner2026';

                UPDATE dbo.MapLayer
                SET Name = CASE Name
                        WHEN N'Bioseksjoner2026' THEN N'Bioseksjoner'
                        WHEN N'Biosoner2026' THEN N'Biosoner'
                    END,
                    Url = N'https://kart.artsdatabanken.no/wms/lkm.aspx?',
                    Layers = CASE Name
                        WHEN N'Bioseksjoner2026' THEN N'seksjoner2017'
                        WHEN N'Biosoner2026' THEN N'soner2017'
                    END,
                    SortOrder = CASE Name
                        WHEN N'Bioseksjoner2026' THEN 40
                        WHEN N'Biosoner2026' THEN 50
                    END
                WHERE Name IN (N'Bioseksjoner2026', N'Biosoner2026');

                UPDATE dbo.MapLayer
                SET SortOrder = 60
                WHERE Name = N'MaritimeGrenser';
            """);
    }
}
