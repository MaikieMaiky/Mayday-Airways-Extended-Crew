namespace MorePlayer
{
    internal static class CrewRules
    {
        internal const int Cap = 8;
        internal static int Clamp(int n) => n < 1 ? 1 : n > Cap ? Cap : n;

        // Keep the vanilla zigzag. The second group extends forward along the aisle.
        internal static float AisleOffset(int candidate) => 1.0f + candidate * 0.95f;
        internal static int Candidate(int ordinal, int attempt) => (ordinal + attempt) % 6;

        internal static float StripScale(int players) => 300f / (62f * players - 10f);
        internal static float ChipWidth(int players) => (600f - (players - 1) * 10f) / players;

        internal static bool MatchingReport(uint[] ids, string[] names, byte[] deaths, uint[] first)
        {
            if (ids == null || names == null || deaths == null || first == null ||
                ids.Length <= 6 || ids.Length > Cap || names.Length != ids.Length ||
                deaths.Length != ids.Length || first.Length != 6) return false;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == 0 || (i < first.Length && first[i] != ids[i])) return false;
                for (int j = 0; j < i; j++) if (ids[i] == ids[j]) return false;
            }
            return true;
        }
    }
}
