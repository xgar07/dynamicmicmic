# PRD - Island (Dynamic Island untuk Windows)

Versi: 0.1 (draft)
Status: Siap dikerjakan bertahap

## 1. Ringkasan
Island adalah aplikasi Windows ringan yang menampilkan pill kecil di tengah atas layar, terinspirasi Dynamic Island iPhone. Pill menampilkan jam saat idle, lalu mengembang untuk menampilkan musik yang sedang diputar dan notifikasi sistem singkat. Fokus utama: **sangat ringan** sehingga nyaman dipakai di laptop spek rendah.

## 2. Masalah dan tujuan
**Masalah:** Aplikasi sejenis sudah ada, tetapi sebagian terasa berat atau terlalu banyak fitur untuk laptop spek rendah.

**Tujuan:**
1. Memberi akses cepat ke info penting (jam, musik, status sistem) tanpa membuka jendela lain.
2. Berjalan mulus di laptop spek rendah (CPU idle < 1%, RAM < 60 MB).
3. Tampilan rapi dan animasi halus, tetapi tetap bisa dimatikan untuk mode hemat.
4. Mudah dikembangkan bertahap lewat vibe coding.

**Bukan tujuan (v1):**
- Dukungan macOS/Linux
- Plugin pihak ketiga
- Sinkronisasi cloud atau akun pengguna
- Integrasi AI, kalender online, dan fitur berat lain

## 3. Pengguna target
Pengguna laptop Windows spek rendah yang sering mendengarkan musik dan ingin kontrol cepat serta tampilan desktop yang lebih modern.

## 4. Platform dan teknologi
- Windows 10 build 19041+ dan Windows 11
- C# + .NET 8 + WPF, MVVM sederhana
- Pengaturan di `%AppData%\Island\settings.json`

## 5. Spesifikasi tampilan (UX)
| State | Ukuran | Isi |
|---|---|---|
| Idle | ~120x32 px | Jam (HH:mm) |
| Expanded | ~380x90 px | Konten sesuai konteks (musik/notifikasi) |
| Pop-up | ~300x56 px | Notifikasi singkat, tampil 3 detik |

- Bentuk: pill hitam, sudut membulat penuh, teks putih, warna aksen cyan (bisa diubah).
- Posisi: tengah atas layar, jarak 8 px dari tepi atas.
- Transisi antar-state: 200-350 ms dengan easing halus.
- Saat idle, area di luar pill tidak boleh menghalangi klik (click-through).
- Island otomatis tersembunyi ketika ada aplikasi fullscreen.

## 6. Fitur dan kriteria penerimaan

### Fase 1 - MVP Island
**Fitur**
- F1.1 Window tanpa border, transparan, selalu di atas, tidak muncul di taskbar/Alt+Tab
- F1.2 State idle menampilkan jam
- F1.3 Mengembang saat hover/klik, mengecil saat kursor keluar (delay 400 ms)
- F1.4 Click-through di luar area pill
- F1.5 Ikon tray dengan menu: Pengaturan, Mulai bersama Windows, Keluar
- F1.6 Single instance
- F1.7 Pilihan monitor: utama atau ikuti kursor

**Kriteria penerimaan**
- Aplikasi terbuka dan pill muncul di tengah atas layar
- Hover memicu animasi mengembang yang halus, keluar kursor memicu mengecil
- Klik di sekitar pill tembus ke aplikasi di bawahnya
- Menjalankan aplikasi kedua tidak membuat pill kedua
- Keluar lewat tray benar-benar menghentikan proses
- Idle: CPU < 1%, RAM < 60 MB (dicek di Task Manager)

### Fase 2 - Musik
**Fitur**
- F2.1 Membaca media yang sedang diputar lewat Windows Media Control API (Spotify, browser, pemutar lain)
- F2.2 Tampilan expanded: judul, artis, thumbnail album, tombol prev/play-pause/next, progress bar
- F2.3 Pop-up otomatis 3 detik saat lagu berganti
- F2.4 Berbasis event, tanpa polling cepat

**Kriteria penerimaan**
- Memutar lagu di Spotify menampilkan judul dan artis yang benar
- Tombol kontrol berfungsi pada pemutar yang didukung
- Saat tidak ada media, island kembali ke tampilan jam tanpa error
- Penggunaan RAM naik tidak lebih dari ~15 MB saat musik aktif

### Fase 3 - Notifikasi sistem ringan
**Fitur**
- F3.1 Baterai: tertanam charger terpasang/dicabut dan peringatan baterai rendah (<= 20%)
- F3.2 Perubahan volume (pop-up dengan bar)
- F3.3 Indikator mikrofon/kamera sedang aktif (jika API memungkinkan)

**Kriteria penerimaan**
- Mencabut/memasang charger memunculkan pop-up dalam 2 detik
- Pop-up hilang otomatis setelah 3 detik dan tidak menumpuk (antrean maksimal 3)
- Tidak ada polling lebih cepat dari 30 detik untuk status baterai

### Fase 4 - Jendela Pengaturan
**Fitur**
- F4.1 Sidebar: Umum, Tampilan, Perilaku, Musik, Tentang
- F4.2 Umum: bahasa (Indonesia/English), mulai bersama Windows, pilihan monitor
- F4.3 Tampilan: ukuran island, warna aksen, durasi animasi, Mode Hemat (matikan animasi dan efek)
- F4.4 Perilaku: delay mengecil, tampilkan jam di mode idle (on/off), sembunyikan saat fullscreen (on/off)
- F4.5 Ekspor dan impor pengaturan ke file JSON
- F4.6 Perubahan pengaturan langsung diterapkan tanpa restart

**Kriteria penerimaan**
- Mengganti bahasa mengubah semua teks UI
- Mode Hemat mematikan animasi dan efek
- Pengaturan bertahan setelah aplikasi ditutup dan dibuka lagi
- Ekspor lalu impor di komputer lain memulihkan pengaturan yang sama
- File pengaturan rusak tidak membuat aplikasi crash (kembali ke default)

### Fase 5 - Opsional (hanya jika diminta)
Kalender hari ini, pengingat waktu ibadah, timer/pomodoro, shelf drag-and-drop file, tangkap layar cepat.

## 7. Persyaratan non-fungsional
- **Performa:** CPU idle < 1%, RAM < 60 MB, startup < 2 detik di laptop target.
- **Stabilitas:** kegagalan satu fitur tidak boleh menjatuhkan aplikasi. Error dicatat di log.
- **Privasi:** tidak ada koneksi internet, telemetry, atau pengumpulan data. Semua data lokal.
- **Keamanan:** tidak meminta hak admin. Autostart memakai kunci registry milik pengguna (`HKCU`).
- **Aksesibilitas dasar:** kontras teks memadai, ukuran teks bisa disesuaikan lewat ukuran island.
- **Lokalisasi:** Bahasa Indonesia (default) dan English.

## 8. Arsitektur singkat
- `IslandWindow` (View) mengikat ke `IslandViewModel`, yang mengelola state: Idle, Expanded, Popup.
- `MediaService`, `BatteryService`, `VolumeService` memancarkan event ke ViewModel.
- `SettingsService` memuat/menyimpan JSON dan memberi tahu perubahan ke seluruh app.
- `StartupService` mengatur autostart. `FullscreenWatcher` mendeteksi aplikasi fullscreen.
- Helper Win32 untuk click-through, tool-window, dan deteksi monitor.

## 9. Skema pengaturan (acuan awal)
```json
{
  "language": "id",
  "startWithWindows": false,
  "monitorMode": "primary",
  "size": "medium",
  "accentColor": "#00E5FF",
  "animationDurationMs": 250,
  "powerSaver": false,
  "collapseDelayMs": 400,
  "showClockWhenIdle": true,
  "hideOnFullscreen": true
}
```

## 10. Risiko dan mitigasi
| Risiko | Dampak | Mitigasi |
|---|---|---|
| Animasi berat di laptop lemah | UI patah-patah | Animasi sederhana, Mode Hemat, uji di laptop target tiap fase |
| API media tidak mengenali beberapa pemutar | Musik tidak muncul | Tampilkan jam saat tidak ada sesi media, tidak crash |
| Window topmost menutupi aplikasi fullscreen | Mengganggu | Deteksi fullscreen dan sembunyikan otomatis |
| Window transparan + click-through bermasalah di sebagian driver | Klik tidak tembus | Siapkan fallback window kecil tanpa transparansi penuh |
| Scope creep | Proyek tidak selesai | Kerjakan per fase, fitur Fase 5 hanya jika diminta |

## 11. Milestone
1. Fase 1 - MVP Island berjalan
2. Fase 2 - Kontrol musik
3. Fase 3 - Notifikasi baterai dan volume
4. Fase 4 - Pengaturan dan bahasa
5. Rilis v0.1: build `Release`, self-contained single file, uji di laptop target

## 12. Cara build rilis (acuan)
```
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```
Gunakan `--self-contained false` agar ukuran kecil (butuh .NET 8 Desktop Runtime terpasang).
