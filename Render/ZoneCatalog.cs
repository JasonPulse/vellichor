using System;
using System.Collections.Generic;

namespace Vellichor.Render;

/// <summary>
/// Maps a server zone id → its zone-geometry DAT, using the SAME id formula the retail client
/// uses (cross-checked against xi-tinkerer's <c>id_mapping.rs</c> and verified on this install:
/// 298 of 299 zone ids 1..299 resolve to real geometry — only 286 is an empty placeholder).
///
///   zone_data file id = 100 + zoneId          for zoneId 0..255
///                     = 83891 + (zoneId-256)   for zoneId 256+
///
/// The file id is resolved to an actual ROM/dir/file path by <see cref="Vellichor.Dat.DatArchive"/>
/// (the FTABLE), so SE's ROM repacks don't matter — the formula is stable, the FTABLE tracks the
/// current location. This replaces the old code-guessing (zone CODES like f_el/f_ta don't match
/// English names, so guessing by code mis-identified zones — e.g. Tahrongi Canyon is f_el, not f_ta).
///
/// Names come from the client's area-name table (decoded to zones.yml).
/// </summary>
public static class ZoneCatalog
{
    /// Fallback when a live id is invalid/missing — West Ronfaure (a known-good starter zone).
    public const int DefaultZoneId = 100;

    /// zone_data DAT file id for a zone id (client formula); -1 for a negative id.
    public static int FileIdFor(int zoneId) =>
        zoneId < 0 ? -1 : zoneId <= 255 ? 100 + zoneId : 83891 + (zoneId - 256);

    /// Friendly zone name, or null if unknown.
    /// The model file for a Mog House map number (0x00A MyroomMapNumber). 0x0100 to 0x0124 run the zone rule
    /// past 255: 0x0123 (Windurst, own nation) is file 391 and 0x0124 (Adoulin) is 392, ROM9/0/2.DAT. The
    /// later numbers sit in a second block at 83191 + number: the second floors 0x0267-0x026A are files
    /// 83806-83809, and 729 (the server's Feretory number) is 83920, the Feretory zone's own file, which is
    /// what pins the base. 745 (the server's Ronfaure-front Mog House) is 83936. Anything else gives -1.
    public static int MogHouseFileId(int mapNumber) => mapNumber switch
    {
        >= 0x100 and <= 0x124 => 100 + mapNumber,
        >= 0x267 and <= 0x2E9 => 83191 + mapNumber,
        _ => -1,
    };

    public static string? NameFor(int zoneId) => Names.TryGetValue(zoneId, out var n) ? n : null;

    private static readonly Dictionary<int, string> Names = Parse();

    private static Dictionary<int, string> Parse()
    {
        var d = new Dictionary<int, string>();
        foreach (var tok in NameData.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = tok.IndexOf('=');
            if (eq > 0 && int.TryParse(tok.AsSpan(0, eq), out var id)) d[id] = tok[(eq + 1)..];
        }
        return d;
    }

    // id=name| … from the client area-name table (UpdateExtractor zones.yml). 299 zones.
    private const string NameData =
        "1=Phanauet Channel|2=Carpenters' Landing|3=Manaclipper|4=Bibiki Bay|5=Uleguerand Range|6=Bearclaw Pinnacle|" +
        "7=Attohwa Chasm|8=Boneyard Gully|9=Pso'Xja|10=The Shrouded Maw|11=Oldton Movalpolos|12=Newton Movalpolos|" +
        "13='Mine Shaft #2716'|14=Hall of Transference|15=Abyssea - Konschtat|16=Promyvion - Holla|17=Spire of Holla|" +
        "18=Promyvion - Dem|19=Spire of Dem|20=Promyvion - Mea|21=Spire of Mea|22=Promyvion - Vahzl|23=Spire of Vahzl|" +
        "24=Lufaise Meadows|25=Misareaux Coast|26=Tavnazian Safehold|27=Phomiuna Aqueducts|28=Sacrarium|" +
        "29='Riverne - Site #B01'|30='Riverne - Site #A01'|31=Monarch Linn|32=Sealion's Den|33=Al'Taieu|" +
        "34=Grand Palace of Hu'Xzoi|35=The Garden of Ru'Hmet|36=Empyreal Paradox|37=Temenos|38=Apollyon|" +
        "39=Dynamis - Valkurm|40=Dynamis - Buburimu|41=Dynamis - Qufim|42=Dynamis - Tavnazia|" +
        "43=Diorama Abdhaljs-Ghelsba|44=Abdhaljs Isle-Purgonorgo|45=Abyssea - Tahrongi|46=Open sea route to Al Zahbi|" +
        "47=Open sea route to Mhaura|48=Al Zahbi|49=none|50=Aht Urhgan Whitegate|51=Wajaom Woodlands|" +
        "52=Bhaflau Thickets|53=Nashmau|54=Arrapago Reef|55=Ilrusi Atoll|56=Periqia|57=Talacca Cove|" +
        "58=Silver Sea route to Nashmau|59=Silver Sea route to Al Zahbi|60=The Ashu Talif|61=Mount Zhayolm|62=Halvung|" +
        "63=Lebros Cavern|64=Navukgo Execution Chamber|65=Mamook|66=Mamool Ja Training Grounds|67=Jade Sepulcher|" +
        "68=Aydeewa Subterrane|69=Leujaoam Sanctum|70=Chocobo Circuit|71=The Colosseum|72=Alzadaal Undersea Ruins|" +
        "73=Zhayolm Remnants|74=Arrapago Remnants|75=Bhaflau Remnants|76=Silver Sea Remnants|77=Nyzul Isle|" +
        "78=Hazhalm Testing Grounds|79=Caedarva Mire|80=Southern San d'Oria [S]|81=East Ronfaure [S]|" +
        "82=Jugner Forest [S]|83=Vunkerl Inlet [S]|84=Batallia Downs [S]|85=La Vaule [S]|86=Everbloom Hollow|" +
        "87=Bastok Markets [S]|88=North Gustaberg [S]|89=Grauberg [S]|90=Pashhow Marshlands [S]|" +
        "91=Rolanberry Fields [S]|92=Beadeaux [S]|93=Ruhotz Silvermines|94=Windurst Waters [S]|" +
        "95=West Sarutabaruta [S]|96=Fort Karugo-Narugo [S]|97=Meriphataud Mountains [S]|98=Sauromugue Champaign [S]|" +
        "99=Castle Oztroja [S]|100=West Ronfaure|101=East Ronfaure|102=La Theine Plateau|103=Valkurm Dunes|" +
        "104=Jugner Forest|105=Batallia Downs|106=North Gustaberg|107=South Gustaberg|108=Konschtat Highlands|" +
        "109=Pashhow Marshlands|110=Rolanberry Fields|111=Beaucedine Glacier|112=Xarcabard|113=Cape Teriggan|" +
        "114=Eastern Altepa Desert|115=West Sarutabaruta|116=East Sarutabaruta|117=Tahrongi Canyon|" +
        "118=Buburimu Peninsula|119=Meriphataud Mountains|120=Sauromugue Champaign|121=The Sanctuary of Zi'Tah|" +
        "122=Ro'Maeve|123=Yuhtunga Jungle|124=Yhoator Jungle|125=Western Altepa Desert|126=Qufim Island|" +
        "127=Behemoth's Dominion|128=Valley of Sorrows|129=Ghoyu's Reverie|130=Ru'Aun Gardens|131=Mordion Gaol|" +
        "132=Abyssea - La Theine|133=Outer Ra'Kaznar [U2]|134=Dynamis - Beaucedine|135=Dynamis - Xarcabard|" +
        "136=Beaucedine Glacier [S]|137=Xarcabard [S]|138=Castle Zvahl Baileys [S]|139=Horlais Peak|" +
        "140=Ghelsba Outpost|141=Fort Ghelsba|142=Yughott Grotto|143=Palborough Mines|144=Waughroon Shrine|145=Giddeus|" +
        "146=Balga's Dais|147=Beadeaux|148=Qulun Dome|149=Davoi|150=Monastic Cavern|151=Castle Oztroja|152=Altar Room|" +
        "153=The Boyahda Tree|154=Dragon's Aery|155=Castle Zvahl Keep [S]|156=Throne Room [S]|" +
        "157=Middle Delkfutt's Tower|158=Upper Delkfutt's Tower|159=Temple of Uggalepih|160=Den of Rancor|" +
        "161=Castle Zvahl Baileys|162=Castle Zvahl Keep|163=Sacrificial Chamber|164=Garlaige Citadel [S]|" +
        "165=Throne Room|166=Ranguemont Pass|167=Bostaunieux Oubliette|168=Chamber of Oracles|169=Toraimarai Canal|" +
        "170=Full Moon Fountain|171=Crawlers' Nest [S]|172=Zeruhn Mines|173=Korroloka Tunnel|174=Kuftal Tunnel|" +
        "175=The Eldieme Necropolis [S]|176=Sea Serpent Grotto|177=Ve'Lugannon Palace|178=The Shrine of Ru'Avitau|" +
        "179=Stellar Fulcrum|180=La'Loff Amphitheater|181=The Celestial Nexus|182=Walk of Echoes|" +
        "183=Maquette Abdhaljs-LegionA|184=Lower Delkfutt's Tower|185=Dynamis - San d'Oria|186=Dynamis - Bastok|" +
        "187=Dynamis - Windurst|188=Dynamis - Jeuno|189=Outer Ra'Kaznar [U3]|190=King Ranperre's Tomb|191=Dangruf Wadi|" +
        "192=Inner Horutoto Ruins|193=Ordelle's Caves|194=Outer Horutoto Ruins|195=The Eldieme Necropolis|" +
        "196=Gusgen Mines|197=Crawlers' Nest|198=Maze of Shakhrami|199=_unnamed_ID-199|200=Garlaige Citadel|" +
        "201=Cloister of Gales|202=Cloister of Storms|203=Cloister of Frost|204=Fei'Yin|205=Ifrit's Cauldron|" +
        "206=Qu'Bia Arena|207=Cloister of Flames|208=Quicksand Caves|209=Cloister of Tremors|210=_unnamed_ID-210|" +
        "211=Cloister of Tides|212=Gustav Tunnel|213=Labyrinth of Onzozo|214=_unnamed_ID-214|215=Abyssea - Attohwa|" +
        "216=Abyssea - Misareaux|217=Abyssea - Vunkerl|218=Abyssea - Altepa|219=_unnamed_ID-219|" +
        "220=Ship bound for Selbina|221=Ship bound for Mhaura|222=Provenance|223=San d'Oria-Jeuno Airship|" +
        "224=Bastok-Jeuno Airship|225=Windurst-Jeuno Airship|226=Kazham-Jeuno Airship|" +
        "227=Ship bound for Selbina ID-227|228=Ship bound for Mhaura ID-228|229=Throne Room [V]|" +
        "230=Southern San d'Oria|231=Northern San d'Oria|232=Port San d'Oria|233=Chateau d'Oraguille|234=Bastok Mines|" +
        "235=Bastok Markets|236=Port Bastok|237=Metalworks|238=Windurst Waters|239=Windurst Walls|240=Port Windurst|" +
        "241=Windurst Woods|242=Heavens Tower|243=Ru'Lude Gardens|244=Upper Jeuno|245=Lower Jeuno|246=Port Jeuno|" +
        "247=Rabao|248=Selbina|249=Mhaura|250=Kazham|251=Hall of the Gods|252=Norg|253=Abyssea - Uleguerand|" +
        "254=Abyssea - Grauberg|255=Abyssea - Empyreal Paradox|256=Western Adoulin|257=Eastern Adoulin|" +
        "258=Rala Waterways|259=Rala Waterways [U]|260=Yahse Hunting Grounds|261=Ceizak Battlegrounds|" +
        "262=Foret de Hennetiel|263=Yorcia Weald|264=Yorcia Weald [U]|265=Morimar Basalt Fields|266=Marjami Ravine|" +
        "267=Kamihr Drifts|268=Sih Gates|269=Moh Gates|270=Cirdas Caverns|271=Cirdas Caverns [U]|272=Dho Gates|" +
        "273=Woh Gates|274=Outer Ra'Kaznar|275=Outer Ra'Kaznar [U1]|276=Ra'Kaznar Inner Court|277=Ra'Kaznar Turris|" +
        "278=Gwora - Corridor|279=Walk of Echoes [P2]|280=Mog Garden|281=Leafallia|282=Mount Kamihr|283=Silver Knife|" +
        "284=Celennia Memorial Library|285=Feretory|286=_unnamed_ID-286|287=Maquette Abdhaljs-LegionB|" +
        "288=Escha - Zi'Tah|289=Escha - Ru'Aun|290=Desuetia - Empyreal Paradox|291=Reisenjima|292=Reisenjima Henge|" +
        "293=Reisenjima Sanctorium|294=Dynamis - San d'Oria [D]|295=Dynamis - Bastok [D]|296=Dynamis - Windurst [D]|" +
        "297=Dynamis - Jeuno [D]|298=Walk of Echoes [P1]|299=Gwora - Throne Room|";
}
