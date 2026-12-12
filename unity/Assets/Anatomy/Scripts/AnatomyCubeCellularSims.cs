namespace Anatomy
{
    /// <summary>Which simulation belongs to which film. A film without one shows its structures and its narration only.</summary>
    public static class CellFilmSims
    {
        public static CellFilmSim Make(CellularFilm film)
        {
            // Their Init follows at once and reads the film description from here.
            CellFilmSimGlycolysis.FilmJson = CellFilmSimPentose.FilmJson = CellFilmSimBetaOxidation.FilmJson = CellFilmSimUrea.FilmJson = CellFilmSimGeneric.FilmJson = film.Json;
            switch (film.Id)
            {
                case "glycolysis": return new CellFilmSimGlycolysis();
                case "pentose-phosphate": return new CellFilmSimPentose();
                case "beta-oxidation": return new CellFilmSimBetaOxidation();
                case "urea-cycle": return new CellFilmSimUrea();
                default: return CellFilmSimGeneric.Handles(film.Json) ? new CellFilmSimGeneric() : null;   // (generated films)
            }
        }
    }
}
