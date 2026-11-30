namespace SolarVoyage.Core.Data.Bodies
{
    /// <summary>천체별로 밝혀진 수준 (02 문서 3번). 정보 창에 보여 준다.</summary>
    public static class ObservationGrades
    {
        public static string For(string englishName, string kind)
        {
            switch (englishName)
            {
                case "Sun": return "태양 — 관측 영상 (SDO 등)";
                case "Earth": case "Moon": case "Mars": return "S — 전체 지형 높이와 사진";
                case "Mercury": case "Venus": case "Ceres": case "Vesta": case "Io": case "Europa": case "Ganymede":
                case "Callisto": case "Enceladus": case "Mimas": case "Tethys": case "Dione": case "Rhea": case "Iapetus":
                case "Titan":
                    return "A — 전체 지도 (탐사선)";
                case "Miranda": case "Ariel": case "Umbriel": case "Titania": case "Oberon": case "Triton": case "Pluto":
                case "Charon":
                    return "B — 일부만 찍힘, 나머지는 추정";
                case "Bennu": case "Ryugu": case "Itokawa": case "Eros": case "Didymos": case "Lutetia": case "Ida":
                case "Gaspra": case "Phobos": case "Deimos": case "Arrokoth":
                    return "C — 탐사선이 만든 3D 모양";
                case "Jupiter": case "Saturn": case "Uranus": case "Neptune":
                    return "가스 행성 — 구름 사진";
            }
            return kind == "dwarf" || kind == "tno" ? "D/E — 지상 관측, 모양 추정" : "E — 궤도와 밝기만 관측, 모양 추정";
        }
    }
}
