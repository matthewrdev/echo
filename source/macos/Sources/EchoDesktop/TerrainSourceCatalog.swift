import Foundation

enum TerrainSourceCatalog {
    static var sources: [TerrainSource] {
        [
            source(
                "usgs-3dep", "USGS 3DEP", .elevation, "United States", "NAVD88",
                "https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer",
                endpoint: "https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer"),
            source(
                "cop30", "Copernicus GLO-30", .elevation, "Global", "EGM2008",
                "https://doi.org/10.5270/esa-c5d3d65"),
            source(
                "cop90", "Copernicus GLO-90", .elevation, "Global", "EGM2008", "https://opentopography.org/developers"),
            source("srtm30", "SRTM 30 m", .elevation, "Near-global", "EGM96", "https://opentopography.org/developers"),
            source("srtm90", "SRTM 90 m", .elevation, "Near-global", "EGM96", "https://opentopography.org/developers"),
            source("nasadem", "NASADEM", .elevation, "Near-global", "EGM96", "https://opentopography.org/developers"),
            source(
                "alos", "ALOS World 3D 30 m", .elevation, "Global", "EGM96", "https://opentopography.org/developers"),
            source(
                "elvis", "Geoscience Australia ELVIS", .elevation, "Australia", "",
                "https://www.ga.gov.au/scientific-topics/national-location-information/elvis-elevation-information-system"
            ),
            source(
                "linz-dem", "LINZ elevation", .elevation, "New Zealand", "",
                "https://www.linz.govt.nz/products-services/data/types-linz-data/elevation-data/access-elevation-data"),
            source(
                "ign-alti", "IGN RGE ALTI", .elevation, "France", "",
                "https://cartes.gouv.fr/rechercher-une-donnee/dataset/IGNF_RGE-ALTI"),
            source(
                "swissalti", "swisstopo swissALTI3D", .elevation, "Switzerland", "LN02",
                "https://www.swisstopo.admin.ch/en/height-model-swissalti3d"),
            source(
                "ea-lidar", "Environment Agency LiDAR DTM", .elevation, "England", "ODN",
                "https://www.data.gov.uk/dataset/01b3ee39-da3f-47b6-83da-dc98e73a461f/lidar-composite-digital-terrain-model-dtm-1m"
            ),
            source(
                "esri-world", "Esri World Imagery", .imagery, "Global", "",
                "https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer",
                endpoint: "https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer",
                credits: "Esri, Vantor, Earthstar Geographics and the GIS User Community"),
            source(
                "usgs-imagery", "USGS Imagery Only", .imagery, "United States", "",
                "https://basemap.nationalmap.gov/arcgis/rest/services/USGSImageryOnly/MapServer",
                endpoint: "https://basemap.nationalmap.gov/arcgis/rest/services/USGSImageryOnly/MapServer"),
            source(
                "naip", "USDA NAIP", .imagery, "United States", "",
                "https://www.usgs.gov/centers/eros/science/usgs-eros-archive-aerial-photography-national-agriculture-imagery-program-naip"
            ),
            source(
                "linz-imagery", "LINZ aerial imagery", .imagery, "New Zealand", "", "https://data.linz.govt.nz/data/"),
            source(
                "linz-satellite", "LINZ satellite imagery", .imagery, "New Zealand", "",
                "https://data.linz.govt.nz/data/"),
            source(
                "ign-ortho", "IGN BD ORTHO", .imagery, "France", "",
                "https://cartes.gouv.fr/rechercher-une-donnee/dataset/IGNF_BD-ORTHO"),
            source(
                "swissimage", "swisstopo SWISSIMAGE", .imagery, "Switzerland", "",
                "https://www.swisstopo.admin.ch/en/orthoimage-swissimage-10"),
            source(
                "sentinel2", "Copernicus Sentinel-2 RGB", .imagery, "Global", "",
                "https://dataspace.copernicus.eu/data-collections/copernicus-sentinel-missions/sentinel-2"),
        ]
    }

    private static func source(
        _ id: String, _ name: String, _ kind: TerrainSourceKind, _ region: String, _ datum: String,
        _ information: String, endpoint: String = "", credits: String? = nil
    ) -> TerrainSource {
        TerrainSource(
            id: id, name: name, kind: kind, region: region, source: endpoint, verticalDatum: datum,
            attribution: credits ?? name, informationURL: information)
    }
}
