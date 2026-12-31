# GEMINI.md - Aturan Agent untuk Proyek "Island"

Dokumen ini adalah aturan tetap untuk agent. Baca juga `PRD.md` sebelum mengerjakan apa pun. Jika ada konflik, `PRD.md` menang untuk soal fitur, `GEMINI.md` menang untuk soal cara kerja dan gaya kode.

## 1. Tentang proyek
Aplikasi desktop Windows bergaya "Dynamic Island": pill kecil di tengah atas layar yang mengembang untuk menampilkan jam, musik, dan notifikasi sistem. Pemilik proyek adalah vibe coder pemula-menengah dengan laptop spek rendah ("laptop kentang"), jadi performa dan kemudahan menjalankan proyek lebih penting daripada efek visual.

## 2. Stack (jangan diganti tanpa izin)
- Bahasa: C# 12, .NET 8
- UI: WPF
- Arsitektur: MVVM sederhana, tanpa framework MVVM berat
- Target OS: Windows 10 (build 19041+) dan Windows 11
- Penyimpanan pengaturan: JSON di `%AppData%\Island\settings.json`
- Dependensi NuGet: seminimal mungkin. Setiap paket baru harus disebut beserta alasannya sebelum ditambahkan. Contoh yang boleh dipertimbangkan: `Hardcodet.NotifyIcon.Wpf` (tray icon) dan `System.Text.Json` (bawaan).

## 3. Aturan performa (prioritas tertinggi)
- Target: CPU idle di bawah 1%, RAM di bawah 60 MB.
- Dilarang polling dengan timer cepat. Gunakan event bila API-nya ada. Timer hanya untuk jam (interval 1 detik) dan hanya aktif saat island terlihat.
- Animasi: hanya `DoubleAnimation`/`Storyboard` pada Width, Height, Opacity, Margin. Durasi 200-350 ms. Tidak boleh ada `BlurEffect` atau `DropShadowEffect` kecuali opsional dan bisa dimatikan.
- Sediakan "Mode Hemat" yang mematikan semua animasi dan efek.
- Jangan memuat gambar besar. Thumbnail album di-resize ke maksimal 96x96 px lalu dibebaskan dari memori saat tidak dipakai.
- Hindari memory leak: lepas event handler dan dispose resource yang `IDisposable`.
- Setelah setiap fase, ingatkan pemilik untuk mengecek Task Manager dan laporkan apakah target tercapai.

## 4. Struktur folder
```
Island/
  App.xaml, App.xaml.cs
  Models/        data murni (Settings, MediaInfo, dll.)
  Services/      logika sistem (MediaService, BatteryService, SettingsService, StartupService)
  ViewModels/    state dan command untuk View
  Views/         XAML (IslandWindow, SettingsWindow)
  Helpers/       utilitas Win32, ekstensi, dll.
  Assets/        ikon dan gambar
```

## 5. Gaya kode
- Nullable reference types aktif. Hindari warning compiler.
- Nama class/method: PascalCase. Field privat: `_camelCase`.
- Satu class per file. Method pendek dan punya satu tugas.
- Komentar singkat dalam Bahasa Indonesia hanya di bagian yang tidak jelas. Jangan mengomentari hal yang sudah jelas.
- Semua teks UI diambil dari file resource bahasa (`Resources/Strings.id.xaml` dan `Strings.en.xaml`), bukan ditulis langsung di XAML.
- Tangani error di tepi sistem (API Windows, file, jaringan). Aplikasi tidak boleh crash karena satu fitur gagal. Fitur yang gagal harus mati dengan tenang dan dicatat di log.
- Log sederhana ke `%AppData%\Island\logs\` dengan rotasi (maksimal 1 MB per file).

## 6. Cara kerja agent
1. Kerjakan satu fase PRD dalam satu waktu. Jangan loncat ke fase berikutnya sebelum pemilik bilang lanjut.
2. Sebelum menulis kode, tulis rencana singkat (maksimal 10 baris): file apa yang dibuat/diubah dan kenapa.
3. Setelah selesai, pastikan `dotnet build` berhasil tanpa error. Jika bisa, jalankan `dotnet run` dan cek bahwa aplikasi terbuka.
4. Akhiri setiap fase dengan ringkasan:
   - Apa yang sudah dibuat
   - Cara menjalankan dan mengetesnya (langkah klik per klik)
   - Masalah yang diketahui
   - Saran langkah berikutnya
5. Jika keputusan ambigu, pilih opsi paling ringan dan catat asumsinya di ringkasan. Bertanya hanya jika benar-benar buntu.
6. Jangan menghapus atau menulis ulang file besar tanpa memberi tahu alasannya.
7. Jangan menjalankan perintah yang mengubah sistem di luar folder proyek (instal global, ubah registry selain kunci autostart milik app, dll.) tanpa izin.

## 7. Komunikasi
- Balas dalam Bahasa Indonesia yang santai dan jelas. Istilah teknis boleh bahasa Inggris, tapi jelaskan singkat jika baru muncul pertama kali.
- Pemilik bukan ahli C#. Beri langkah konkret, bukan teori panjang.
- Kalau ada error, jelaskan penyebab dalam satu-dua kalimat lalu langsung beri perbaikan.

## 8. Hal yang dilarang
- Mengubah stack tanpa izin (misal pindah ke Electron atau Tauri).
- Menambah telemetry, analytics, atau koneksi internet yang tidak ada di PRD.
- Menyimpan data pribadi pengguna di luar `%AppData%\Island\`.
- Menambah fitur di luar fase yang sedang dikerjakan.
- Mengklaim sesuatu sudah berfungsi tanpa benar-benar membangun atau mengujinya.

## 9. Definition of Done (per fase)
- [ ] Build sukses tanpa error dan tanpa warning penting
- [ ] Semua kriteria penerimaan fase di `PRD.md` terpenuhi
- [ ] Target performa dicek dan hasilnya dilaporkan
- [ ] Setelah menjalankan aplikasi untuk uji/ukur, baca `island.log` dan laporkan baris ERROR sebelum menyatakan selesai.
- [ ] Ringkasan fase dan cara tes sudah diberikan
