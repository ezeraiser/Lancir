# Lancir — AI Agent Dokümantasyonu (Ana Dosya)

Bu dosya, bu depoda çalışan **tüm AI agent'lar için ana referans kaynaktır**. Herhangi bir AI agent bu repoya geldiğinde, ilk bu dosyayı okumalı ve gerektiğinde `.claude/agents/` altındaki ayrıntılı agent dosyalarına bakmalıdır.

---

## Proje Hakkında

**Lancir**, Windows için bir oyun kütüphanesi başlatıcısı (game library launcher). WPF ve .NET 10 ile yazılmıştır. Kullanıcının oyun klasörlerini tarar, Steam / SteamGridDB / IGDB üzerinden kapak ve detayları eşleştirir, oynama süresini takip eder ve Steam kütüphanesini (oynama süresi ve başarımlar dahil) içe aktarabilir.

### Proje Yapısı

```
src/Lancir.Core    - Tarama, eşleştirme, Steam/IGDB istemcileri, oynama süresi takibi, SQLite/EF Core veritabanı
src/Lancir.App     - WPF arayüzü (CommunityToolkit.Mvvm, WPF-UI, LibVLCSharp ile video oynatma)
src/Lancir.Tests   - xUnit testleri
artifacts/         - Yayın klasörleri ve zip dosyaları
.claude/agents/    - AI agent rolleri, prompt'ları, görevleri ve talimatları
```

### Teknoloji Yığını

- .NET 10 SDK (`global.json`)
- WPF, WPF-UI 4.3.0, CommunityToolkit.Mvvm 8.3.2
- Entity Framework Core 10 + SQLite
- LibVLCSharp + VideoLAN.LibVLC.Windows (video oynatma)
- SkiaSharp (görsel işleme)
- xUnit + coverlet.collector (test)

---

## AI Agent Rolleri

Aşağıdaki agent rolleri `.claude/agents/` klasöründe ayrı dosyalarda saklanır. Her birinin kendi prompt'u, sorumlulukları, sahip olduğu dosyaları ve tetikleyicileri vardır.

| No | Agent | Dosya | Ana Sorumluluk |
|----|-------|-------|----------------|
| 1 | **Build & Release Agent** | `.claude/agents/build-release-agent.md` | Derleme, test, yayın (dotnet build/test/publish, versiyon güncelleme) |
| 2 | **Settings & Config Agent** | `.claude/agents/settings-config-agent.md` | Ayarlar (`settings.json`), `AppSettings`, `SettingsService`, DPAPI şifreleme |
| 3 | **Database & EF Core Agent** | `.claude/agents/database-efcore-agent.md` | `LibraryDbContext`, migrations, entity önbelleği, `ReloadAsync` |
| 4 | **Steam & External APIs Agent** | `.claude/agents/steam-external-apis-agent.md` | Steam, SteamGridDB, IGDB entegrasyonları, eşleştirme skoru |
| 5 | **UI & ViewModel Agent** | `.claude/agents/ui-viewmodel-agent.md` | WPF arayüzü, ViewModel, data binding, pencereler |
| 6 | **Testing & Quality Agent** | `.claude/agents/testing-quality-agent.md` | xUnit testleri, test kapsamı, kalite |
| 7 | **Documentation & Changelog Agent** | `.claude/agents/documentation-changelog-agent.md` | Dokümantasyon, sürüm notları, lisans dosyaları |

Her bir agent dosyası şunları içerir:
- **Rol tanımı**
- **Sorumluluklar**
- **Sahip olduğu dosyalar / klasörler**
- **Tetikleyiciler (örnek komutlar)**
- **Kod standartları / dikkat edilecekler**

Agentlerin tam listesi ve kısa özetleri için: `.claude/agents/index.md`

---

## Genel Kurallar (Tüm Agentler İçin)

1. **Önce bu dosyayı okuyun.** `CLAUDE.md`, tek gerçeklik kaynağıdır.
2. **Agent dosyalarına referans verin.** Belirli bir görev için ilgili agent dosyasını açın ve talimatlarını uygulayın.
3. **Türkçe dille çalışın.** Projenin ana dili Türkçe; kod yorumları, commit mesajları, log metinleri ve dokümantasyon Türkçe olmalıdır.
4. **Versiyon kontrolü.** Her sürüm değişikliğinde `src/Lancir.App/Lancir.App.csproj` içindeki `<Version>`, `<AssemblyVersion>`, `<FileVersion>`, `<InformationalVersion>` değerleri güncellenmelidir.
5. **Testleri çalıştırın.** Kod değişikliği yaptıktan sonra `dotnet test Lancir.sln -c Release` ile tüm testlerin (şu anda 128) geçtiğinden emin olun.
6. **Build hatası bırakmayın.** `dotnet build Lancir.sln -c Release` 0 hata, 0 uyarı ile tamamlanmalıdır.
7. **Gizli verileri asla repoya yüklemeyin.** Steam API anahtarı gibi secretler `SecretProtector` ile şifrelenir ve `%AppData%\Lancir\settings.json` içinde saklanır. Repoya asla eklenmez.

---

## Yayın Akışı (Release Workflow)

Kullanıcı bir 'artifact' (yayın / publish / release) istediğinde şu adımlar izlenir:

1. `src/Lancir.App/Lancir.App.csproj` içinde versiyon numarasını bir üst patch sürüme yükselt (örn. `1.2.4.2` → `1.2.4.3`). `<Version>`, `<AssemblyVersion>`, `<FileVersion>`, `<InformationalVersion>` değerleri aynı olmalıdır.
2. `dotnet build Lancir.sln -c Release` çalıştır (0 hata, 0 uyarı).
3. `dotnet test Lancir.sln -c Release` çalıştır (tüm testler geçmeli).
4. `dotnet publish src/Lancir.App/Lancir.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/Lancir-<versiyon>-win-x64` çalıştır.
5. `artifacts/Lancir-<versiyon>-win-x64.zip` oluştur.
6. `artifacts/` klasöründe sürüm değişiklik dosyası oluştur (örn. `Lancir_1.2.4.3_Degisiklikler.md`).
7. `.claude/agents/agent-log.md` dosyasına en üste yeni bir kayıt ekle (format: `### [GG.AA.YYYY] — [Agent Adı] — [İşlem Türü]`).

---

## Kritik Geçmiş Sorunlar (Referans)

Aşağıdaki sorunlar daha önce yaşanmış ve düzeltilmiştir; yeni agent'lar için referans olabilir:

- **Steam App ID ve oyun detayları anında yansımıyor olma:** `MatchPickerService` ayrı bir `DbContext` kullanıyordu ve `GetLibraryAsync()` EF Core önbelleğinden eski entity'yi döndürüyordu. Çözüm olarak `LibraryService.RefreshGameAsync()` (ReloadAsync ile) eklendi ve `LibraryViewModel.OpenDetailsAsync()` bunu kullanmaya başlandı.
- **Ayar değişikliğinde bildirim eksikliği:** `SettingsService.Save()` değişiklikten sonra `SettingsChanged` eventi fırlatmıyordu. Event eklendi.
- **Başka bağlamın yazdığı oyun verisinin arayüze yansımaması:** Süre takibi, toplu eşleştirme, görsel sıkıştırma ve ayrıntı penceresi ayrı `LibraryDbContext` örnekleriyle yazıyor; kütüphanenin bağlamı eski kopyayı tutuyordu. Çözüm: `LibraryDbContext.GamesSaved` olayı (her kayıttan sonra değişen oyun kimlikleri), `LibraryViewModel` başka bağlamdan gelenleri `RefreshGameAsync` ile yeniler ve `GameRefreshed` ile detay panelini bilgilendirir; `GetLibraryAsync` izlenen kopyaları veritabanından tazeler (kaydedilmemiş düzenlemeler korunur). Yeni bir yazma yolu eklerken ek bir şey yapmaya gerek yok; olay otomatik tetiklenir.

---

## Dosya İlişkileri

- `AGENTS.md` → Bu dosyaya (`CLAUDE.md`) yönlendirme yapar.
- `CLAUDE.md` → Ana ve kapsamlı dokümantasyon dosyasıdır.
- `.claude/agents/` → Her agent için ayrı `.md` dosyası barındırır.
- `.claude/agents/agent-log.md` → Agent hareket günlüğü (ne yapıldı, kim tarafından, ne zaman).

## Agent Hareket Günlüğü Kullanımı

Bir AI agent bu repoda bir işlem yaptığında, `.claude/agents/agent-log.md` dosyasına en üste yeni bir kayıt eklemelidir. Kayıt formatı:

```
### [GG.AA.YYYY] — [Agent Adı] — [İşlem Türü]
- **Dosyalar:** `dosya1`, `dosya2`
- **Açıklama:** Ne yapıldı
- **Not:** Ek bilgi (varsa)
```

Bu sayede herhangi bir zaman diliminde hangi agent'ın hangi dosyada neyi değiştirdiği takip edilebilir.

