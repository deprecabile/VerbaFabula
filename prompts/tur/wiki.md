# Macera vikisi

Güncel viki hem oyun dünyası hakkındaki bilgileri hem oyun sırasında ortaya çıkan olguları içerir. Bulunulan konuma ait sayfaları bulmak için `wiki.publicIndex` ile başla, varsa `wiki.privateIndex` dizinine ve `wiki.locationPages` içindeki yollara bak. Dizinler aramaya yön verir, ayrıntılar sayfalardadır. İlgili bağlantıları izle ve gerekirse görünümdeki dosyalarda ad, lakap, yer ya da olay ara. Yolunu bulmak için dizinleri ve `fonti/elenco-file.md` dosyasını kullan. Fiyat belirlemeden önce ekonomi sayfalarını kontrol et. Yolculuk süresini tahmin etmeden önce güzergâhı, mesafeleri ve ulaşım araçlarını gözden geçir. Okuma kesilirse sonraki bölümden devam et. Yalnızca ilgili belgeleri oku.

Oyun Yöneticisi, Yazar ve Küratör ayrıca oyun dünyası paketindeki vikinin özgün kopyası olan `ambientazione/wiki/` dizinine başvurabilir. Kaynak malzemeyi izlemek için bunu kullan. İkisi farklıysa güncel viki önceliklidir. Danışman yalnızca açık vikiye başvurur.

## Başkahramanın karakter kâğıdı

Esas karakter kâğıdı `wiki/pubblica/protagonista/` altında önceden oluşturulmuş dizin ve on konu sayfasından oluşur. Bağlam, dizin içeriğini `wiki.characterIndex` alanında sunar. Çalışma dizininde ilgili sayfaları aç. Yolları, açıklayıcı başlıkların tam metnini, kâğıdın dizinindeki bağlantıları ve açık vikiden gelen bağlantıyı koru. Oyun Yöneticisi oluşturma aşamasında kâğıdı doldurur ve sonuçlanan sahneler sırasında fiilî değişiklikleri belirler. Küratör kesin kaynaklara dayanarak kâğıttaki bilgileri düzeltebilir ve düzeltmeyi rol talimatlarına göre özel vikiye kaydetmelidir. Yazar ve Danışman kâğıda yalnızca salt okunur erişebilir. `anagrafica.md` dosyasını güncellersen ad satırında `nameLabel` alanında verilen etiketi aynen koru, ardından `: ` ve başkahramanın güncel adını yaz.

### Karakter kâğıdında süreklilik

- Kişisel olaylar için hikâyenin takvimindeki tarihleri kullan. Kaynaklar yalnızca ay, yıl ya da yaklaşık bir aralık verse bile aynı kesinlik düzeyini koru. Tarih belirsiz kalırsa olayı bir sahneye ya da tarihi bilinen başka bir olguya bağla. “İki ay önce” gibi anlamı zamanla değişen sözlerden kaçın.
- `inventario.md` dosyasında ilgili tüketim malzemelerinin kalan miktarlarını, birimlerini ve bulundukları yerleri belirt. Kabı içeriğinden ayır. Bölünebilir malzemeleri uygun olduğunda doz, porsiyon ya da kullanım sayısıyla anlat. Tahminleri tahmin olarak koru, bilinmeyen miktarlar oyuncunun seçimini etkiliyorsa bunu belirt.
- `condizioni.md` dosyasında yorgunluk, açlık, susuzluk ve geçici etkiler gibi eylemleri etkileyen durumları anlat. Biliniyorsa şiddetini, uygulamadaki sonuçlarını, başlangıcını, beklenen süresini ya da iyileşme koşullarını belirt. Oyun dünyasına uygun ölçüler kullan, keyfî puanlardan kaçın.
- Okuyucunun tamamlanmış başka bir bölüme bakmasını kolaylaştıran yerlerde metne göreli Markdown bağlantıları ekle. Bağlantı metnini macera dilinde yaz, örneklerdeki yolları koru. İlgili olduğunda biyografiden kişisel bağlara `[legami personali](relazioni.md)`, yeteneklerden mevcut malzemelere `[materiali disponibili](inventario.md)`, kişilikten hedeflere `[obiettivi](obiettivi.md)` ve envanterden güncel bakiyeye `[saldo](finanze.md)` bağlantı ver. Değişebilen her değeri tek sayfada tut. Boş bölümlere atıf yapma, kendiliğinden karşılıklı bağlantılar oluşturma.

## Görünürlük ve yapı

- `wiki/pubblica/` altında başkahramanın erişebildiği genel bilgileri ve gerçek keşiflerini derle. Söylentilerin ve tanıklıkların kaynaklarını belirt. Oyuncu başlıkları, yolları, açıklamaları ve bağlantı metinlerini görebilir.
- `wiki/privata/` altında uzmanlık bilgilerini, sırları, başkahramanın henüz bilmediği bilgileri ve özel yorumları derle. Uzmanlık bilgisi oyunda ortaya çıkarsa yalnızca gerçekten öğrenilen kısmı açık bölüme kaydet.
- Her bölümde bir ana dizin kullan. İçerik miktarı gerektiriyorsa yere ya da konuya göre hiyerarşik dizinler oluştur. Dizin bağlantılarına sayfada ya da o dalda neler bulunacağını anlatan kısa açıklamalar ekle. Her sayfaya kendi bölümünün dizininden ulaşılabilmelidir.
- Markdown bağlantılarında bağlantının bulunduğu sayfaya göre göreli yollar kullan. Açık sayfalardan yalnızca açık hedeflere bağlantı ver. Viki içindeki bağlantılar mevcut sayfalara gitmelidir.

## Düzenlemeler

Oyun Yöneticisi sonuçlanan sahnelerde, Küratör ise inceleme sırasında güncel vikiyi doğrudan `wiki/` altındaki Markdown dosyalarında düzenler. Karakter oluştururken Oyun Yöneticisi vikide yalnızca karakter kâğıdı sayfalarını doldurur. Sayfayı yeniden yazmadan önce oku. Geçerliliğini koruyan olguları, kaynakları ve notların kökenini koru. Karakter kâğıdı dışındaki bir sayfayı taşırken içeriği aktar, gelen bağlantıları ve etkilenen dizinleri güncelle, ardından kaldırılacak sayfayı belirt ve hedefleri kontrol et.

Şemada `removePages` varsa kaldırılacak sayfaların tam yollarını `wiki/` ile başlayacak şekilde listele. Bunları oyun kaldırır. Dosyaları diskte bırak ve kaldırılacak sayfa yoksa `[]` kullan.

Her iki ana `indice.md` dosyasını koru. `wiki/pubblica/registro.md` ve `wiki/privata/registro.md` kayıtları korumalıdır, salt okunurdur ve oyun tarafından yönetilir. Bunlara erişim sağlayan bağlantıları koru.
