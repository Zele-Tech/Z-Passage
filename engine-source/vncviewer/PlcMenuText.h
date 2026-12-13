// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// Z-Passage: native HMI menu labels (not upstream translations).
#ifndef PLC_MENU_TEXT_H
#define PLC_MENU_TEXT_H
#include <string>
namespace plc {
struct MenuText { const char* lang; const wchar_t *view,*connection,*settings,*fit,*fullscreen,*refresh,*info,*close,*hmiSettings,*local,*error,*saved,*pin; };
inline const MenuText& menuText(const std::string& lang) {
  static const MenuText labels[] = {
    {"en",L"View",L"Connection",L"Settings",L"Fit to window",L"Full screen (F11)",L"Refresh screen",L"Connection information",L"Close HMI",L"Open HMI settings",L"Local menu (F8)",L"Cannot open HMI settings.",L"Changes to saved settings apply to new sessions.",L"Pin toolbar"},
    {"hr",L"Prikaz",L"Veza",L"Postavke",L"Prilagodi prozoru",L"Cijeli zaslon (F11)",L"Osvježi prikaz",L"Informacije o vezi",L"Zatvori HMI",L"Otvori postavke HMI-ja",L"Lokalni izbornik (F8)",L"Postavke HMI-ja se ne mogu otvoriti.",L"Promjene spremljenih postavki vrijede za nove sesije.",L"Prikvači alatnu traku"},
    {"de",L"Ansicht",L"Verbindung",L"Einstellungen",L"An Fenster anpassen",L"Vollbild (F11)",L"Anzeige aktualisieren",L"Verbindungsinformationen",L"HMI schließen",L"HMI-Einstellungen öffnen",L"Lokales Menü (F8)",L"HMI-Einstellungen können nicht geöffnet werden.",L"Einstellungen gespeichert.",L"Symbolleiste anheften"},
    {"fr",L"Affichage",L"Connexion",L"Paramètres",L"Adapter à la fenêtre",L"Plein écran (F11)",L"Actualiser l’affichage",L"Informations de connexion",L"Fermer HMI",L"Ouvrir les paramètres HMI",L"Menu local (F8)",L"Impossible d’ouvrir les paramètres HMI.",L"Paramètres enregistrés.",L"Épingler la barre d’outils"},
    {"es",L"Vista",L"Conexión",L"Ajustes",L"Ajustar a la ventana",L"Pantalla completa (F11)",L"Actualizar pantalla",L"Información de conexión",L"Cerrar HMI",L"Abrir ajustes HMI",L"Menú local (F8)",L"No se pueden abrir los ajustes HMI.",L"Ajustes guardados.",L"Fijar barra de herramientas"},
    {"pt",L"Vista",L"Ligação",L"Definições",L"Ajustar à janela",L"Ecrã inteiro (F11)",L"Atualizar ecrã",L"Informações de ligação",L"Fechar HMI",L"Abrir definições HMI",L"Menu local (F8)",L"Não foi possível abrir as definições HMI.",L"Definições guardadas.",L"Fixar barra de ferramentas"},
    {"pl",L"Widok",L"Połączenie",L"Ustawienia",L"Dopasuj do okna",L"Pełny ekran (F11)",L"Odśwież ekran",L"Informacje o połączeniu",L"Zamknij HMI",L"Otwórz ustawienia HMI",L"Menu lokalne (F8)",L"Nie można otworzyć ustawień HMI.",L"Ustawienia zapisane.",L"Przypnij pasek narzędzi"},
    {"sl",L"Prikaz",L"Povezava",L"Nastavitve",L"Prilagodi oknu",L"Celozaslonsko (F11)",L"Osveži prikaz",L"Podatki o povezavi",L"Zapri HMI",L"Odpri nastavitve HMI",L"Lokalni meni (F8)",L"Nastavitev HMI ni mogoče odpreti.",L"Nastavitve shranjene.",L"Pripni orodno vrstico"},
    {"it",L"Visualizza",L"Connessione",L"Impostazioni",L"Adatta alla finestra",L"Schermo intero (F11)",L"Aggiorna schermo",L"Informazioni connessione",L"Chiudi HMI",L"Apri impostazioni HMI",L"Menu locale (F8)",L"Impossibile aprire le impostazioni HMI.",L"Impostazioni salvate.",L"Fissa barra degli strumenti"},
    {"cs",L"Zobrazení",L"Připojení",L"Nastavení",L"Přizpůsobit oknu",L"Celá obrazovka (F11)",L"Obnovit obrazovku",L"Informace o připojení",L"Zavřít HMI",L"Otevřít nastavení HMI",L"Místní nabídka (F8)",L"Nelze otevřít nastavení HMI.",L"Nastavení uložena.",L"Připnout panel nástrojů"},
    {"tr",L"Görünüm",L"Bağlantı",L"Ayarlar",L"Pencereye sığdır",L"Tam ekran (F11)",L"Ekranı yenile",L"Bağlantı bilgileri",L"HMI kapat",L"HMI ayarlarını aç",L"Yerel menü (F8)",L"HMI ayarları açılamadı.",L"Ayarlar kaydedildi.",L"Araç çubuğunu sabitle"},
    {"ru",L"Вид",L"Соединение",L"Настройки",L"Подогнать под окно",L"Полный экран (F11)",L"Обновить экран",L"Сведения о соединении",L"Закрыть HMI",L"Открыть настройки HMI",L"Локальное меню (F8)",L"Не удалось открыть настройки HMI.",L"Настройки сохранены.",L"Закрепить панель инструментов"},
    {"nl",L"Beeld",L"Verbinding",L"Instellingen",L"Aanpassen aan venster",L"Volledig scherm (F11)",L"Scherm vernieuwen",L"Verbindingsinformatie",L"HMI sluiten",L"HMI-instellingen openen",L"Lokaal menu (F8)",L"HMI-instellingen kunnen niet worden geopend.",L"Instellingen opgeslagen.",L"Werkbalk vastzetten"},
    {"hu",L"Nézet",L"Kapcsolat",L"Beállítások",L"Ablakhoz igazítás",L"Teljes képernyő (F11)",L"Képernyő frissítése",L"Kapcsolati információk",L"HMI bezárása",L"HMI-beállítások megnyitása",L"Helyi menü (F8)",L"A HMI-beállítások nem nyithatók meg.",L"Beállítások mentve.",L"Eszköztár rögzítése"},
    {"zh-CN",L"视图",L"连接",L"设置",L"适应窗口",L"全屏 (F11)",L"刷新屏幕",L"连接信息",L"关闭 HMI",L"打开 HMI 设置",L"本地菜单 (F8)",L"无法打开 HMI 设置。",L"保存的设置更改适用于新会话。",L"固定工具栏"},
    {"zh-TW",L"檢視",L"連線",L"設定",L"符合視窗大小",L"全螢幕 (F11)",L"重新整理畫面",L"連線資訊",L"關閉 HMI",L"開啟 HMI 設定",L"本機選單 (F8)",L"無法開啟 HMI 設定。",L"儲存的設定變更適用於新工作階段。",L"固定工具列"},
    {"ja",L"表示",L"接続",L"設定",L"ウィンドウに合わせる",L"全画面 (F11)",L"画面を更新",L"接続情報",L"HMI を閉じる",L"HMI 設定を開く",L"ローカルメニュー (F8)",L"HMI 設定を開けません。",L"保存した設定の変更は新しいセッションに適用されます。",L"ツールバーを固定"},
    {"ko",L"보기",L"연결",L"설정",L"창에 맞춤",L"전체 화면 (F11)",L"화면 새로 고침",L"연결 정보",L"HMI 닫기",L"HMI 설정 열기",L"로컬 메뉴 (F8)",L"HMI 설정을 열 수 없습니다.",L"저장한 설정 변경은 새 세션에 적용됩니다.",L"도구 모음 고정"},
    {"he",L"תצוגה",L"חיבור",L"הגדרות",L"התאמה לחלון",L"מסך מלא (F11)",L"רענון מסך",L"פרטי חיבור",L"סגירת HMI",L"פתיחת הגדרות HMI",L"תפריט מקומי (F8)",L"לא ניתן לפתוח את הגדרות HMI.",L"שינויים בהגדרות השמורות חלים על הפעלות חדשות.",L"הצמדת סרגל כלים"},
    {"ar",L"عرض",L"اتصال",L"الإعدادات",L"ملاءمة النافذة",L"ملء الشاشة (F11)",L"تحديث الشاشة",L"معلومات الاتصال",L"إغلاق HMI",L"فتح إعدادات HMI",L"القائمة المحلية (F8)",L"تعذر فتح إعدادات HMI.",L"تطبق تغييرات الإعدادات المحفوظة على الجلسات الجديدة.",L"تثبيت شريط الأدوات"},
    {"hi",L"दृश्य",L"कनेक्शन",L"सेटिंग्स",L"विंडो में फ़िट करें",L"पूर्ण स्क्रीन (F11)",L"स्क्रीन रीफ़्रेश करें",L"कनेक्शन जानकारी",L"HMI बंद करें",L"HMI सेटिंग्स खोलें",L"स्थानीय मेनू (F8)",L"HMI सेटिंग्स नहीं खुल सकीं।",L"सहेजी गई सेटिंग्स के परिवर्तन नए सत्रों पर लागू होते हैं।",L"टूलबार पिन करें"},
    {"vi",L"Hiển thị",L"Kết nối",L"Cài đặt",L"Vừa với cửa sổ",L"Toàn màn hình (F11)",L"Làm mới màn hình",L"Thông tin kết nối",L"Đóng HMI",L"Mở cài đặt HMI",L"Menu cục bộ (F8)",L"Không thể mở cài đặt HMI.",L"Thay đổi cài đặt đã lưu áp dụng cho phiên mới.",L"Ghim thanh công cụ"},
    {"th",L"มุมมอง",L"การเชื่อมต่อ",L"การตั้งค่า",L"พอดีกับหน้าต่าง",L"เต็มหน้าจอ (F11)",L"รีเฟรชหน้าจอ",L"ข้อมูลการเชื่อมต่อ",L"ปิด HMI",L"เปิดการตั้งค่า HMI",L"เมนูภายใน (F8)",L"ไม่สามารถเปิดการตั้งค่า HMI ได้",L"การเปลี่ยนแปลงการตั้งค่าที่บันทึกมีผลกับเซสชันใหม่",L"ปักหมุดแถบเครื่องมือ"},
    {"id",L"Tampilan",L"Koneksi",L"Pengaturan",L"Sesuaikan dengan jendela",L"Layar penuh (F11)",L"Segarkan layar",L"Informasi koneksi",L"Tutup HMI",L"Buka pengaturan HMI",L"Menu lokal (F8)",L"Tidak dapat membuka pengaturan HMI.",L"Perubahan pengaturan tersimpan berlaku untuk sesi baru.",L"Sematkan bilah alat"},
  };
  for (const auto& t : labels) if (lang == t.lang) return t;
  return labels[0];
}
}
#endif
