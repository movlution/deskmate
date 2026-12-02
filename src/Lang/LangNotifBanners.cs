using System;
using System.Collections.Generic;

namespace Deskmate
{
    static partial class Lang
    {
        static void AddNotifBanners(Dictionary<string, string> en)
        {
            AddOnce(en, "Semua", "All");
            AddOnce(en, "Banner dan bunyi Windows mati, Deskmate yang menampilkan", "Windows banners and sounds are off, and Deskmate shows them");
            AddOnce(en, "Banner dan bunyi Windows mati; pesan di notch, notifikasi lain di Dock", "Windows banners and sounds are off; messages show in the notch, other notifications go to the Dock");
            AddOnce(en, "Pesan di notch, notifikasi lain di Dock", "Messages in the notch, other notifications in the Dock");
            AddOnce(en, "Matikan banner dan bunyi Windows untuk semua aplikasi? Notifikasi sistem Windows, seperti keamanan, pembaruan, dan alarm, tetap lewat Windows. Kamu bisa mengembalikannya kapan saja.", "Turn off Windows banners and sounds for every app? Windows system notifications, such as security, updates, and alarms, still go through Windows. You can restore them any time.");
            AddOnce(en, "Matikan", "Turn off");
            AddOnce(en, "Batal", "Cancel");
            AddOnce(en, "{0} aplikasi dimatikan banner dan bunyinya, {1} tetap di Windows", "{0} apps have banner and sound off, {1} stay with Windows");
            AddOnce(en, "Aplikasi dikelola", "Managed apps");
            AddOnce(en, "Kembalikan semua banner Windows", "Restore all Windows banners");
            AddOnce(en, "Kembalikan banner dan bunyi Windows untuk semua aplikasi ke keadaan semula?", "Restore Windows banners and sounds for every app to how they were?");
            AddOnce(en, "Kembalikan", "Restore");
            AddOnce(en, "Banner Windows dikembalikan", "Windows banners restored");
            AddOnce(en, "Akses notifikasi Windows", "Windows notification access");
            AddOnce(en, "Notifikasi Windows terbaca", "Windows notifications can be read");
            AddOnce(en, "Tidak terbaca. Buka Pengaturan Windows › Privasi › Notifikasi dan izinkan", "Cannot be read. Open Windows Settings › Privacy › Notifications and allow it");
            AddOnce(en, "Tetap dari Windows", "Stays with Windows");
            AddOnce(en, "Keamanan, pembaruan, alarm, dan pesan sistem. Aplikasi yang memutar bunyinya sendiri, seperti WhatsApp dan Discord, tetap berbunyi.", "Security, updates, alarms, and system messages. Apps that play their own sound, such as WhatsApp and Discord, still make it.");
            AddOnce(en, "Bunyi notifikasi Deskmate", "Deskmate notification sound");
            AddOnce(en, "Satu bunyi sistem Windows saat notifikasi benar-benar tampil", "One Windows system sound when a notification actually shows");
            AddOnce(en, "Biarkan banner Windows", "Keep the Windows banner");
            AddOnce(en, "{0} notifikasi dari {1} aplikasi masuk", "{0} notifications from {1} apps arrived");
            AddOnce(en, "{0} notifikasi masuk", "{0} notifications arrived");
        }
    }
}
