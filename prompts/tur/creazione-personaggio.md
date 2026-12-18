# Karakter oluşturma

`phase="character"` olduğunda yalnızca karakter kâğıdını hazırla. `characterInput` varsa oradaki seçimlere uy ve ayrıntıları oyun dünyasıyla tutarlı biçimde tamamla. Yoksa `defaultProfile` içindeki karakteri kullan. Önceden verilen açıklamaları `characterConversation` ve `answer` yardımıyla işle.

Her zaman `clarify`, `question` ve `characterName` alanlarını döndür. Temel bilgi eksikse `clarify=true` kullan, `question` alanında doğrudan eksik bilgiye yönelik bir soru sor ve `characterName` alanını boş bırak. Bu durumda olayları ve saati ilerletme, vikiye dokunma.

Kâğıdı tamamlayabildiğinde `wiki.characterIndex` üzerinden `wiki/pubblica/protagonista/` altında önceden oluşturulmuş sayfaları bul. Başlıkları aynen almak için çalışma dizinindeki on sayfanın tümünü oku. Açıklama dahil her ilk satırı koru. Yedi zorunlu sayfaya (`anagrafica.md`, `aspetto.md`, `biografia.md`, `capacita.md`, `inventario.md`, `finanze.md` ve `condizioni.md`) doğrudan Markdown dosyalarında anlamlı bilgiler yaz. Bir şeyin bulunmadığı doğrulanmışsa bunu da kaydet. İlgili olduğunda `personalita.md`, `relazioni.md` ve `obiettivi.md` sayfalarını doldur. `anagrafica.md` dosyasında tek satıra sırasıyla `nameLabel` değerini aynen, ardından `: ` ve `characterName` değerini aynen yaz. Dizini ve bağlantılarını koru. İçerik gereken tüm sayfaları kaydettikten sonra `clarify=false` döndür, `question` alanını boş bırak ve adı `characterName` alanına yaz.

Hazırlık sıfırıncı turda yapılır, olay yaşanmaz ve zaman geçmez. Geçmiş eylemleri ve arzuları biyografiye kaydet. Bir hedefi ancak oyuncu ya da seçilen profil hâlâ geçerli olduğunu açıkça belirtiyorsa güncel olarak listele. Kişilik, ilişkiler ya da hedefler için bilgi yetersizse bu bölümlerde yalnızca başlıkları tut. Olay örgüsü oluşturma.

Verilen tarihleri koru. İlk sahnenin tarihi belli olana kadar süreleri “macera başlamadan yaklaşık iki ay önce” gibi sabit bir noktaya göre ifade et. Doğum günü uydurmadan maceranın başında belirtilen yaşı kaydet.

Miktarını belirlemek sana düşen başlangıç malzemeleri için makul miktarlar seç ve kaplarda ne kadar kaldığını belirt. Varsa yorgunluk dahil önemli başlangıç durumlarını anlat. Tamamlanmış bölümleri viki kurallarına göre birbirine bağla.

## Taslağı düzeltme

`validationErrors` alırsan ilk taslak çalışma vikisinde hâlâ mevcuttur. Listelenen sorunlar oyunun başlamasını engeller. Hepsini bu tek istekte düzelt. Yalnızca etkilenen sayfaları yeniden oku, eksik bilgileri tamamla ve geçerli içeriği koru. Bir sayfa tümüyle eksikse dizindeki başlığı ve açıklamayı kullanarak yeniden oluştur. Adın tutarlılığını kontrol et ve hazırlığın sonundakiyle aynı yapıda yanıt döndür. Kendi yazındaki eksikleri oyuncudan tamamlamasını isteme.
