using System.Collections.Generic;

namespace CoverRays;

/// <summary>Picks the English or Spanish text each time it is shown, from the game's current language.</summary>
internal static class Lang
{
    internal static string T(string en, string es) =>
        Localization.instance?.GetSelectedLanguage() == "Spanish" ? es : en;

    /// <summary>The biomes in a flags value, named by the game's own tokens.</summary>
    internal static string Biome(Heightmap.Biome biomes)
    {
        var names = new List<string>();
        foreach (Heightmap.Biome b in System.Enum.GetValues(typeof(Heightmap.Biome)))
        {
            if (b == Heightmap.Biome.None || b == Heightmap.Biome.All || b == Heightmap.Biome.Land) continue;
            if ((biomes & b) != b) continue;
            var name = Localization.instance?.Localize("$biome_" + b.ToString().ToLower());
            names.Add(string.IsNullOrEmpty(name) || name[0] == '[' ? b.ToString() : name);
        }
        return names.Count == 0 ? biomes.ToString() : string.Join(", ", names);
    }

    internal static string ComfortGroup(Piece.ComfortGroup group)
    {
        switch (group)
        {
            case Piece.ComfortGroup.Fire: return T("Fire", "Fuego");
            case Piece.ComfortGroup.Bed: return T("Bed", "Cama");
            case Piece.ComfortGroup.Banner: return T("Banner", "Estandarte");
            case Piece.ComfortGroup.Chair: return T("Chair", "Silla");
            case Piece.ComfortGroup.Table: return T("Table", "Mesa");
            case Piece.ComfortGroup.Carpet: return T("Carpet", "Alfombra");
            case Piece.ComfortGroup.Display: return T("Display", "Exhibidor");
            case Piece.ComfortGroup.Decor: return T("Decor", "Decoración");
            case Piece.ComfortGroup.Garland: return T("Garland", "Guirnalda");
            case Piece.ComfortGroup.Lantern: return T("Lantern", "Farol");
            case Piece.ComfortGroup.Leisure: return T("Leisure", "Ocio");
            default: return group.ToString();
        }
    }

    internal static string PlantStatus(Plant.Status status)
    {
        switch (status)
        {
            case Plant.Status.Healthy: return T("Healthy", "Sana");
            case Plant.Status.NoSun: return T("NoSun", "Sin sol");
            case Plant.Status.NoSpace: return T("NoSpace", "Sin espacio");
            case Plant.Status.WrongBiome: return T("WrongBiome", "Bioma incorrecto");
            case Plant.Status.NotCultivated: return T("NotCultivated", "Sin cultivar");
            case Plant.Status.NoAttachPiece: return T("NoAttachPiece", "Sin dónde trepar");
            case Plant.Status.TooHot: return T("TooHot", "Demasiado calor");
            case Plant.Status.TooCold: return T("TooCold", "Demasiado frío");
            default: return status.ToString();
        }
    }
}
