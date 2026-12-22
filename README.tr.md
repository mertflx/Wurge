<p align="right"><a href="README.md">English</a> · <b>Türkçe</b></p>

<p align="center"><img src="src/Wurge.App/Assets/icon-source.png" width="112" alt="Wurge logosu"></p>
<h1 align="center">Wurge</h1>
<p align="center">Windows'ta biriken önbellek ve gereksiz dosyaları bulur, Geri Dönüşüm Kutusu'na taşır.<br>
<a href="https://github.com/jithin-sabu/purge-app">Purge</a>'ün Windows sürümü: aynı arayüz, Windows için sıfırdan yazılmış motor ve anahtar istemeyen yapay zekâ taraması.</p>

<p align="center"><img src="docs/genel-bakis.png" width="820" alt="Genel Bakış: diskin neyle dolu olduğu ve temizlenebilecekler"></p>

*Wurge is the Windows version of Purge: the same interface, a cleaning engine written for Windows, and an AI scan that needs no key. The app speaks Turkish and English.*

## Ne yapar

| Bölüm | İçerik |
|---|---|
| Genel Bakış | Diskin neyle dolu olduğu, tek tıkla güvenli temizlik, salt okunur disk haritası |
| Önbellekler | Tarayıcı, uygulama ve ekran kartı önbellekleri, günlükler, çökme dökümleri, bir haftadan eski geçici dosyalar |
| Geliştirici | npm, pip, Gradle, NuGet, Cargo… önbellekleri ve uzun süredir dokunulmamış projelerdeki `node_modules` benzeri klasörler |
| Büyük Dosyalar | Büyük dosyalar, birebir kopyalar, indirilmiş yapay zekâ modelleri |
| Kaldırıcı | Uygulamalar (kendi kaldırma programlarıyla), silinen uygulamaların artıkları, komut satırı araçları |
| Yapay Zekâ | Kuralların tanımadığı klasörleri bilgisayardaki [opencode](https://opencode.ai) ile yorumlar |

| | |
|---|---|
| ![Önbellekler listesi](docs/onbellekler.png) | ![Disk haritası](docs/disk-haritasi.png) |
| **Önbellekler.** Her satır ne olduğunu ve silinince ne olacağını yazar. | **Disk haritası.** Geri kalan alanı ne kaplıyor, tek bakışta. |
| ![Temizlik onayı](docs/onay.png) | ![Temizlik bitti](docs/bitti.png) |
| **Onay.** Neyin taşınacağı ve hangi uygulamanın açık olduğu önceden görünür. | **Sonuç.** Taşınan alan ve kalan öğeler. |

<details><summary>Açık tema</summary>

![Genel Bakış, açık tema](docs/genel-bakis-acik.png)

</details>

Görüntüler örnek veriyle alınmıştır.

## Güvenlik

- Temizlik varsayılan olarak Geri Dönüşüm Kutusu'na gider. Kutuya sığmayan öğe silinmez, yerinde kalır. Wurge kutuyu boşaltmaz.
- **Kalıcı olarak sil** yalnızca siz seçip ikinci kez onaylarsanız çalışır; aynı güvenlik denetimlerinden geçer, geri alınamaz. Zamanlanmış temizlik hiçbir zaman kalıcı silmez.
- Tarama önce güvenle temizlenebilecek yerlere bakar, büyük dosyalar ve disk haritası en sona kalır. Altta hangi adımda ve hangi klasörde olduğu görünür.
- Kaldırıcı tüm diskleri birlikte listeler; daha yeni yılı da kurulu olan eski sürümleri ve Windows kayıtlarına göre altı aydır açılmayan uygulamaları üstte önerir.
- 5 MB üzerindeki fotoğraf, video, belge ve arşivlerin birebir kopyaları da bulunur; hiçbiri kendiliğinden silinmez.
- Birden fazla disk varsa Genel Bakış'tan disk seçilebilir. Uygulama önbellekleri Windows diskindedir; diğer disklerde büyük dosyalar, eski proje klasörleri ve kurulu uygulamalar aranır.
- Her yol, taşınmadan hemen önce yeniden denetlenir. Windows, Program Files, bağlantılı klasörler ve parola/geçmiş/ayar klasörleri reddedilir.
- Tek tıkla ve zamanlanmış temizlik yalnızca **Güvenle Temizlenebilir** öğeleri alır.
- İstisna: komut satırı araçlarını kendi paket yöneticisi kaldırır, uygulamaları kendi kaldırma programı. Bunlar kutuya gitmez.

## Yapay zekâ taraması

![Yapay Zekâ Taraması: opencode çıktısı ve öneriler](docs/yapay-zeka.png)

Bilgisayarda opencode varsa menüde kendiliğinden görünür. Wurge arka planda `opencode run` komutunu, opencode'un ücretsiz modellerinden biriyle çalıştırır; anahtar istemez ve saklamaz. İsterseniz opencode'da tanımlı kendi modelinizi seçebilirsiniz.

- **Gönderilen:** en fazla 60 uygulama klasörünün yolu, boyutu ve yaşı. Wurge kullanıcı adınızı bu yollardan çıkarır; dosya adları ve içerikleri gönderilmez. opencode ise her isteğe kendi sistem notunu ekler ve orada kendi klasör yolları, yani Windows kullanıcı adınız geçer. İlk kullanımda izin istenir.
- **Yetkisi:** ajanın bütün araçları kapalıdır. Yalnızca Wurge'ün seçtiği klasörleri etiketler, sonuçlar her zaman **Önce Kontrol Et** olur.
- Ücretsiz modellerin kullanım sınırı vardır. Sınır dolarsa Wurge ne zaman yeniden deneneceğini yazar.

## Komut satırı

```powershell
wurge-cli scan            # önbellek, geliştirici, büyük dosya ve artık taraması
wurge-cli scan --ai       # yapay zekâ taramasıyla birlikte
wurge-cli ai              # yalnızca yapay zekâ taraması
wurge-cli clean --safe    # güvenli öğeleri listeler, onayınızla kutuya taşır
wurge-cli models          # opencode'daki modeller
```

## Derleme

.NET 10 SDK gerekir.

```powershell
dotnet test tests/Wurge.Tests
```

```powershell
./publish.ps1
```

Çıktı `dist` klasörüne yazılır. Çalışması için Windows 10 2004 veya üstü ve WebView2 Runtime (Windows 11'de hazır gelir) gerekir.

Arayüz `src/Wurge.App/ui` içinde, derleme adımı olmayan düz HTML/CSS/JS'dir. Klasörü yerel bir web sunucusuyla açarsanız örnek veriyle çalışır.

## Lisans ve kaynaklar

MIT. Tasarım, metinlerin çoğu ve marka simgeleri [Jithin Sabu'nun Purge](https://github.com/jithin-sabu/purge-app) projesinden gelir (MIT, bkz. [LICENSE](LICENSE)); logo onun logosundan uyarlanmıştır. Purge ile resmî bir bağı yoktur.
Yazı tipleri: Onest ve Nunito (SIL OFL). Simgeler: Lucide (ISC). Arayüz: Preact ve htm. Ürün logoları sahiplerinin markalarıdır.
