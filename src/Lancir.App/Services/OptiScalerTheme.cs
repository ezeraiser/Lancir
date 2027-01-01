using System.Windows;
using System.Windows.Media;

namespace Lancir.App.Services;

/// <summary>
/// OptiScaler sayfasına Lancir'ın görünümünü veren stil: sayfanın kendi stilinden sonra yüklenir. Vurgu rengi ve metin
/// renkleri WPF kaynaklarından okunur, böylece Windows'un vurgu rengi neyse sayfada da odur.
/// </summary>
public static class OptiScalerTheme
{
    /// <summary>Sayfanın zemini: kendi sayfasında pencerenin, sekmede oyun panelinin rengi.</summary>
    public static string Background(bool inPanel) => inPanel ? "#101114" : "#202020";

    /// <param name="inPanel">Oyun panelindeki sekme için: başlık ve oyun listesi gizlenir, başlıktan yalnızca Basit / Ayrıntılı geçişi kalır.</param>
    public static string Css(bool inPanel) => Base(Background(inPanel)) + (inPanel ? Panel : "");

    private const string Panel =
        """

        header { position:static; padding:0; } header h1, header .top, header .top > :not(.sec) { display:none; } header .top:has(> .sec) { display:flex; justify-content:flex-end; padding-bottom:8px; } #yonMesaj { padding-bottom:8px; }
        #yon { display:none !important; } #app { padding-top:0; }
        #tabs { top:8px; max-height:calc(100vh - 70px); } section { scroll-margin-top:12px; }
        """;

    private static string Base(string background) =>
        $$"""
          :root {
            --bg:{{background}}; --panel:#2b2b2b; --panel2:#323232; --line:#3a3a3a; --text:#ffffff; --dim:#c5c5c5;
            --ok:#34d399; --warn:#f2b45a; --bad:#ff99a4; --chg:#3b3222;
            --accent:{{Color("SystemAccentColorPrimary", "#60cdff")}}; --on-accent:{{Color("TextOnAccentFillColorPrimary", "#000000")}};
          }
          body { font:13px/1.4 "Segoe UI Variable Text","Segoe UI",sans-serif; }
          ::selection { background:var(--accent); color:var(--on-accent); }
          ::-webkit-scrollbar { width:12px; height:12px; }
          ::-webkit-scrollbar-thumb { background:#ffffff40; border:4px solid transparent; border-radius:6px; background-clip:padding-box; }
          ::-webkit-scrollbar-thumb:hover { background-color:#ffffff80; } ::-webkit-scrollbar-corner { background:transparent; }

          /* başlık: Lancir sayfalarının başlığı gibi; dil Lancir'dan gelir */
          header { border-bottom:0; padding:6px 4px 12px 0; gap:8px; }
          header h1 { font:600 26px/1.3 "Segoe UI Variable Display","Segoe UI",sans-serif; flex-basis:100%; }
          header h2 { font-size:17px; font-weight:600; } #dil { display:none; }
          #yon, #app { max-width:none; margin:0; padding-left:0; padding-right:4px; }

          button, label.btn { font:400 13px "Segoe UI Variable Text","Segoe UI",sans-serif; border-radius:4px; padding:6px 12px; color:var(--on-accent); transition:background .1s, opacity .1s; }
          button:hover:not(:disabled) { opacity:.9; }
          button.secondary, label.btn.secondary { background:#ffffff0f; border:1px solid #ffffff14; color:var(--text); }
          button.secondary:hover:not(:disabled) { background:#ffffff15; opacity:1; }
          :focus-visible { outline:2px solid #fff; outline-offset:1px; }

          /* kartlar */
          section, #summary { background:#ffffff0d; border:1px solid #0000001a; border-radius:8px; padding:12px 16px; margin-bottom:10px; }
          #summary { padding:10px 16px; gap:6px 20px; margin-bottom:4px; }
          h3 { font-size:14px; font-weight:600; color:var(--text); margin-bottom:8px; }
          .item { min-height:36px; padding:3px 0; border-top:1px solid #ffffff12; } .item.changed { padding:3px 8px; margin:0 -8px; }
          .one { border-top-color:#ffffff12; min-height:28px; }

          /* sol menü: Lancir ayarlarının sol menüsü gibi */
          #app { grid-template-columns:200px minmax(0,1fr); gap:10px 18px; }
          #tabs { top:104px; gap:2px; max-height:calc(100vh - 160px); }
          .tab { position:relative; border:0; border-radius:4px; padding:8px 12px; color:var(--text); }
          .tab:hover:not(:disabled) { background:#ffffff0f; } .tab.on { background:#ffffff0f; }
          .tab.on::before { content:""; position:absolute; left:0; top:9px; bottom:9px; width:3px; border-radius:2px; background:var(--accent); }
          #nav a { font-size:12px; padding:4px 10px; } #nav a:hover { background:#ffffff0f; } section { scroll-margin-top:110px; }

          /* giriş alanları */
          input[type=text], input[type=number], select { background:#ffffff0f; border:1px solid #ffffff14; border-bottom-color:#ffffff8a; border-radius:4px; height:30px; padding:3px 9px; font:13px "Segoe UI Variable Text","Segoe UI",sans-serif; }
          input[type=text]:focus, input[type=number]:focus { outline:0; border-bottom:2px solid var(--accent); background:#1e1e1eb3; }
          select option { background:#2c2c2c; color:#fff; } input[type=range] { accent-color:var(--accent); }
          input[type=checkbox] { width:18px; height:18px; }
          /* aç/kapa ayarları: Lancir'daki anahtar */
          .ctl .switch { flex-direction:row-reverse; gap:10px; }
          .ctl .switch input { appearance:none; position:relative; width:40px; height:20px; border:1px solid #ffffff8b; border-radius:10px; background:#0000001a; cursor:pointer; transition:background .12s; }
          .ctl .switch input::after { content:""; position:absolute; top:3px; left:3px; width:12px; height:12px; border-radius:6px; background:#ffffffc8; transition:left .12s; }
          .ctl .switch input:checked { background:var(--accent); border-color:var(--accent); } .ctl .switch input:checked::after { left:23px; background:var(--on-accent); }
          .ctl .switch input:indeterminate { background:#ffffff1f; } .ctl .switch input:indeterminate::after { left:13px; background:#ffffffc8; }

          .pill { font-size:11.5px; line-height:20px; padding:0 9px; border-radius:11px; border-color:#ffffff24; }
          .pill.on { background:#ffffff24; color:var(--text); border-color:transparent; }
          .q { width:17px; height:17px; line-height:15px; padding:0; border-color:#ffffff30; } .q:hover, .q.on { color:var(--on-accent); }
          .badge { border-radius:9px; }

          /* oyun listesi */
          .games { background:transparent; border:0; border-collapse:separate; border-spacing:0 4px; font-size:13px; }
          .games th { background:transparent; font-weight:400; font-size:12px; padding:4px 12px; }
          .games td { background:#ffffff0d; border:0; padding:10px 12px; } .games tbody tr:hover { background:transparent; } .games tbody tr:hover td { background:#ffffff15; }
          .games td:first-child { border-radius:8px 0 0 8px; } .games td:last-child { border-radius:0 8px 8px 0; }
          .games .act button { padding:5px 11px; margin-left:6px; } .tag { font-size:11.5px; padding:1px 9px; border-radius:10px; }

          @media (max-width:1000px) { .games td, .games th { padding-left:7px; padding-right:7px; } .games th { white-space:normal; } .games .name { margin-right:0; white-space:normal; } .games .act { white-space:normal; } .games .act button { margin:2px 0 2px 4px; } }

          /* açılır kutular ve kaydetme çubuğu */
          #tip { background:#2c2c2c; border:1px solid #ffffff1a; border-radius:8px; padding:10px 13px; box-shadow:0 8px 24px #0006; }
          dialog { background:#2b2b2b; border:1px solid #ffffff1a; border-radius:8px; padding:20px 24px; box-shadow:0 16px 48px #0008; } dialog h2 { font-size:18px; }
          dialog .foot { margin-top:18px; } dialog .foot button { flex:1; }
          #bar { background:#2b2b2bf5; border:1px solid #ffffff1a; border-radius:8px; left:0; right:4px; bottom:8px; padding:10px 16px; box-shadow:0 8px 24px #0006; } #bar .in { max-width:none; }
          @media (max-width:760px) { #app { grid-template-columns:1fr; } #tabs { flex-direction:row; } .tab.on::before { display:none; } }
          """;

    private static string Color(string key, string fallback) =>
        Application.Current.TryFindResource(key) is Color c ? $"#{c.R:x2}{c.G:x2}{c.B:x2}" : fallback;
}
