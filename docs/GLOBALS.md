# Named globals

One line per identified global. Shared file: append only. Format: `address | size | name | meaning | owner`.
Owner = the `src/Colonization.Game` folder that models it. Conventions: [ARCHITECTURE.md](ARCHITECTURE.md);
save-file layout of these globals: [SAVEFORMAT.md](SAVEFORMAT.md); map layers: [FORMATS.md](FORMATS.md).

<!-- State/ (save format, see docs/SAVEFORMAT.md) -->
0x73340 | w | SaveAssignMissing | Nonzero when the COLONIZATIONSAVES: assign is missing, so saves go to the current dir | State
0x76C64 | w | SaveVersion | Save-file version, 0x0049 | State
0x7705A | w | MapCells | Allocated map layer size (w*h, 0x1050) | State
0x77036 | l | MapTerrainPtr | Map layer 0 (terrain) | State
0x7703A | l | MapMaskPtr | Map layer 1 (unit/colony/road mask) | State
0x7703E | l | MapPathPtr | Map layer 2 (path region / last visitor) | State
0x77042 | l | MapVisibilityPtr | Map layer 3 (site score / visibility bits) | State
0x77056 | w | ViewX | Map view x (saved per player in 0x7A5BA) | State
0x77058 | w | ViewY | Map view y | State
0x7705E | w | ViewZoom | Map view word 3 | State
0x7706A | w | SaveTailWord | Saved after the route maps | State
0x771A0 | str | SaveNameShort | "Colony" | State
0x771A8 | str | SaveNameAssign | "COLONIZATIONSAVES:Colony" | State
0x771C2 | str | SaveExt | ".sav" | State
0x77950 | str | SaveMagic | "COLONIZE" | State
0x78388 | b | Report78388 | Saved in the reports block | State
0x7A2F2 | str | SavePath | Current save file name | State
0x7A45C | w | HintFlags | Header +0x00 | State
0x7A45E | w | GameFlags | Header +0x02; 0x20 = reveal map | State
0x7A460 | w | Flags460 | Header +0x04 | State
0x7A462 | w | OptionFlags | Header +0x06; bits 2/4/8 = sound options | State
0x7A464 | w | StartParameter | Header +0x08 | State
0x7A466 | w | Year | Header +0x0A | State
0x7A468 | w | Season | Header +0x0C; 0 spring, 1 autumn | State
0x7A46A | w | Turn | Header +0x0E | State
0x7A46E | w | ActiveUnit | Header +0x12 | State
0x7A470 | w | CurrentPlayer | Header +0x14 | State
0x7A472 | w | ViewNation | Header +0x16 | State
0x7A474 | w | HumanNation | Header +0x18 | State
0x7A476 | w | DwellingCount | Header +0x1A | State
0x7A478 | w | UnitCount | Header +0x1C | State
0x7A47A | w | ColonyCount | Header +0x1E | State
0x7A47C | w | TradeRouteCount | Header +0x20 | State
0x7A482 | b | Difficulty | Header +0x26 | State
0x7A485 | 25 | FatherOwners | Per-father owning nation, 0xFF = none | State
0x7A4B6 | 8w | RoyalForce | Royal expeditionary force counts | State
0x7A4C6 | 16w | GoodsSeeds | Random 600..1000 per goods at new game | State
0x7A4E6 | 4 | EventFlags | Event bitset (n-1) | State
0x7A4EA | 4x0x34 | Players | Player records (leader, country, control) | State
0x7A5BA | 4x6 | PlayerViews | Saved map view per player | State
0x7A8F2 | 12 | Report7A8F2 | Saved in the reports block | State
0x7A8FE | 48x0xCA | Colonies | Colony records | State
0x7CEDE | 300x0x1C | Units | Unit records | State
0x7EFCA | 4x0x13C | Nations | European nation records | State
0x7F4DA | 12x0x4A | TradeRoutes | Trade routes | State
0x7F870 | 84x0x12 | Dwellings | Native dwelling records | State
0x7FE58 | 8x0x4E | Tribes | Tribe records | State
0x806A4 | 4 | UnitsPerNation | Unit count per European nation (<0xC9) | State
0x806A8 | 4 | ColoniesPerNation | Colony count per nation | State
0x806AC..0x806D4 | 4 each | Report806xx | Reports block bytes (0x806C4 = 4 swapped words) | State
0x806D8 | 0x4C | Report806D8 | Reports block | State
0x80742 | 4w | Report80742 | Reports block | State
0x80752 | 16w | Tail80752 | Saved after the route maps | State
0x80772 | 0x10 | Report80772 | Reports block | State
0x80782..0x808C2 | 6x0x40 | Report807xx | Reports block tables | State
0x80902..0x8092A | | Report809xx | Reports block (0x10, 8, 8, 8, 0x80) | State
0x80B7A | w | EuropeEntryX | Current player's Europe entry x | State
0x80B7C | w | EuropeEntryY | Current player's Europe entry y | State
0x80D4C | w | MapWidth | 58 | State
0x80D4E | w | MapHeight | 72 | State
0x80D82 | 16w | Tail80D82 | Saved after 0x80752 | State
0x80DA2 | 0x10E | LandRoutes | Land-route chunk map | State
0x80EB0 | 0x10E | SeaRoutes | Sea-route chunk map | State
0x810D0 | 10 | SlotValid | Slot list: per-slot valid-save flag | State
0x826C2 | l | Tail826C2 | Saved after the junk long | State

<!-- Rules/ + Logic/Random (Names/Labels loader FUN_00033dbc, FUN_00033a3a; RNG). See src/Colonization.Game/Rules/*.cs -->
0x76CB4..0x76CBD | 10 | UiColors | @COLORS palette indices for report/UI text (0x76CBA not loaded; defaults 68,149,8,128,47,138,149,134,128,138) | Rules
0x76CD8 | w | PediaMiscCount | PediaSmall @MISCELLANEOUS entry count | Rules
0x76CDA | 4 | NationColor | @COUNTRY col 1: nation palette colour (defaults 12,9,14,13; runtime: FUN_0003a532 sets the REF nation to 15, FUN_0003a544 restores) | Rules
0x76CDE | 8 | TribeColor | @TRIBES col 5: tribe palette colour | Rules
0x79268 | w | RandSeed | rand()/srand() state (FUN_00011b18/FUN_00011b46), initially 0 | Rules
0x79E20 | l | TimerTicks | Tick counter read by FUN_00015fb4; seeds srand in FUN_000403d4 | Rules
0x7A4EA+0x00 | str | NationLeaderName | @LEADERNAME col 0 (in Players record) | Rules
0x7A4EA+0x18 | str | NationColonyName | @COLONYNAME line ("New England"); addresses 0x7A502/536/56A/59E | Rules
0x7A4EA+0x32 | w | NationColonyNameCounter | Next Colony.txt name index (hunk62_start) | Rules
0x7A5D2 | 29x0x10 | TerrainTable | name w, +2 move, +3 defence/25%, +4 work turns, +5 AI site value, +6 best cash yield (computed), +7..+15 yields | Rules
0x7A7A2 | 23x0x0E | UnitTypes | name w, +2 icon, +4 moves*3, +5 defence, +6 attack, +7 holds, +8 size(99=no board), +9 hammers/32, +10 tools/10, +11 pursuit, +12 evade, +13 AI flags | Rules
0x7A8F2 | 4x3 | LeaderTraits | @LEADERNAME cols 1..3 (signed personality values) | Rules
0x7EFCA+0x32 | 4x2 | NationStart | @SCENARIO first line: start (x,y) per nation | Rules
0x7F4BA | 8x4 | ColonistClasses | @CLASS name w, value w | Rules
0x7F852 | 5x6 | TribeLevels | @LEVELS name, settlement, plural (string ids) | Rules
0x800C8 | 8x6 | TribeNames | @TRIBES plural, adjective, treasure (string ids) | Rules
0x800F8 | 42x0x0C | BuildingTypes | name w, +2 unused(-1), +3 prev, +4 next, +5 layout size, +6 group, +7 tools/10, +8 min pop, +9 col5, +10 hammers w | Rules
0x802F0 | 28x8 | JobTypes | name w, expert name w, +4 skill level w, +6 Europe price w (-1 none) | Rules
0x803D0 | 25x6 | Fathers | name w, +2 type, +3..+5 weight per era (<1600, 1600-1699, >=1700) | Rules
0x80466 | 6w | FoundingTypes | @FOUNDING names | Rules
0x80472 | 16x9 | CargoMarket | init bid min/max, min/max bid, spread, rise/fall volume, drift, volume shift | Rules
0x80502 | 6x6 | EuropeOffers | +1 unit type, +2 constant, +3 -1, +4 price w (code-defined) | Rules
0x80526 | 14 | ResourceSiteValue | @RESOURCE col 1 | Rules
0x80534 | 20w | CargoNames | @CARGO names | Rules
0x8055C | 4w | CountryNames | @COUNTRY names | Rules
0x80564 | 4w | NationalityNames | @NATIONALITY | Rules
0x8056C | 4w | NationAbbrevs | @NATIONABBREV | Rules
0x80574 | 4w | HomePorts | @HOMEPORT | Rules
0x8057C | 4w | MissionPrefixes | @MISSION | Rules
0x80584 | 2w | SeasonNames | @SEASONS | Rules
0x80588 | 13w | OrderNames | @ORDERS names | Rules
0x805A2 | 5w | OtherTerrainNames | @OTHER_NAMES | Rules
0x805AC | 14w | ResourceNames | @RESOURCE names | Rules
0x805C8 | 5w | DifficultyNames | @DIFFICULTY | Rules
0x805D2 | 10w | ActionNames | @ACTIONS | Rules
0x805E6 | 4w | ValueNames | @VALUES | Rules
0x805EE | 5w | AttitudeNames | @ATTITUDE | Rules
0x805F8 | 5w | AttitudinalNames | @ATTITUDINAL | Rules
0x80602 | nw | PediaMiscNames | PediaSmall @MISCELLANEOUS entries | Rules
0x8063E | 13 | OrderKeys | @ORDERS key characters | Rules
0x8064C | 3w | LabelCMisc | Labels @CMISC | Rules
0x80652 | 10w | LabelCTitle | Labels @CTITLE | Rules
0x80666 | 19w | LabelCMessage | Labels @CMESSAGE | Rules
0x8068C | 3w | LabelEuro | Labels @EUROLABEL | Rules
0x80692 | 9w | LabelRoute | Labels @ROUTE | Rules
0x809AC | 4w | LabelInfo | Labels @INFO | Rules
0x809B4 | 221w | LabelMisc | Labels @MISC | Rules
0x825A8 | 15 | BuildingGroupLayout | Written by FUN_000339b6 (group → layout size), reused as colony-layout scratch in hunk95 | Rules

<!-- World/ (map encoding, generator, renderer; see docs/FORMATS.md "Map encoding") -->
0x73C18 | w | MinimapEnabled | Minimap is drawn only when nonzero (FUN_000215f6) | World
0x74542 | w | MapWindowTilesX | Map window width in 16-px tiles, ceil(pixels/16) (15 in the main view) | World
0x74544 | w | MapWindowTilesY | Map window height in 16-px tiles (12) | World
0x77046 | l | TerrainSheetPtr | Terrain.ss sprite sheet used by the map renderer | World
0x7704E | l | Phys0SheetPtr | Phys0.ss sprite sheet (rivers, relief, forest, roads, resources, coasts) | World
0x77064 | w | MapRadiusMode | Nonzero = draw the 5x5 radius view; value is the radius rule 1..4 (FUN_00020e5e) | World
0x77068 | w | MapDisplayMode | Terrain display mode: 2 = forest shown as (t&7)|8, 3 = forest hidden (FUN_00021430) | World
0x7706C | b[29] | ResourceByTerrain | Resource row per effective terrain type (0 = minerals) | World
0x770CC | b[32] | MinimapColours | Palette index per terrain code for the minimap | World
0x77244 | b[] | DirectionTables | dx4/dy4, dx8/dy8 (N,NE,E,SE,S,SW,W,NW) and 20-tile radius offsets, contiguous to 0x77289 | World
0x77944 | w | OptLandMass | Customize New World: land mass 0..2 | World
0x77946 | w | OptLandForm | Customize New World: land form 0..2 (2 = broad walks) | World
0x77948 | w | OptTemperature | Customize New World: temperature 0..2 | World
0x7794A | w | OptClimate | Customize New World: climate 0..2 | World
0x7794C | w | OptAge | Customize New World: erosion rounds - 1 | World
0x80FBE | w | ViewLeft | First visible tile column (hunk73_start) | World
0x80FC0 | w | ViewTop | First visible tile row | World
0x80FC2 | w | ViewRight | Last visible column | World
0x80FC4 | w | ViewBottom | Last visible row | World
0x80FC6 | w | ViewTileW | Pixels per tile, 16 >> zoom | World
0x80FC8 | w | ViewTileH | Pixels per tile, 16 >> zoom | World
0x80FCA | w | ViewTilesX | Visible columns | World
0x80FCC | w | ViewTilesY | Visible rows | World
0x80FDA | w | ViewPadX | Padding columns when the map is narrower than the window | World
0x80FDC | w | ViewPadY | Padding rows | World
0x8101C | w | MinimapLeft | Minimap top-left tile column | World
0x8101E | w | MinimapTop | Minimap top-left tile row | World
0x81816 | b[4] | GenWalkBox | World generator land-walk bounding box (min x, min y, max x, max y) | World
0x81E88 | b[24] | TileDrawScratch | Per-tile renderer state to 0x81E9F (0x81E8E centre x, 0x81E90 bottom y, 0x81E96 source raw, 0x81E97 shown type, 0x81E9B land-neighbour mask, 0x81E9C corner codes) | World

<!-- Logic/Colonies (colony production, jobs, build queue, colony turn; src/Colonization.Game/Logic/Colonies) -->
0x782F8 | b[20] | InputGoods | Raw material consumed per goods slot (-1 none), used by FUN_0004dc6e net | Logic/Colonies
0x78349 | b[25] | JobBuilding | Base building per indoor job 9..18 (-1 for field jobs); unit type for jobs 19..24 | Logic/Colonies
0x78362 | b[23] | UnitJob | Colony job/specialty of each unit type, -1 = cannot work in a colony | Logic/Colonies
0x7837B | b[6] | RadiusTiles | Tiles per radius class (1, 4, 8, 12, 20) | Logic/Colonies
0x7839A | - | ColonyUiFlags | Colony-screen caches (UI only; not modelled in State) | Logic/Colonies
0x783AE | - | ColonyUiFlags2 | Colony-screen caches (UI only; not modelled in State) | Logic/Colonies
0x825B8 | l | CurrentColonyPtr | Colony record selected by FUN_0004d13e; 0x825BC = its index | Logic/Colonies
0x825BE | w[20] | ColonyProduction | Per-goods production of the current colony (FUN_0004f0a8) | Logic/Colonies
0x825FF | b | CenterFood | Food from the colony square | Logic/Colonies
0x82601 | b | CenterGoods | Secondary goods of the colony square (-1 none); 0x82602 = amount | Logic/Colonies
0x82603 | b | FishFood | Food landed by fishermen | Logic/Colonies
0x82604 | b | DepletionCounter | Miner pressure on ore/silver resources, consumed by FUN_0005f834 | Logic/Colonies
0x82605 | b | ColonyIsHuman | Current colony belongs to the human (messages, sounds) | Logic/Colonies
0x82606 | b | ColonyMessageShown | A message was shown during this colony turn (zooms to the colony via FUN_0006c44a) | Logic/Colonies
0x82608 | w[20] | ColonyConsumption | Consumption per goods | Logic/Colonies
0x82630 | w[20] | ColonyDeficit | Consumption not covered by production | Logic/Colonies
0x82658 | w[20] | ColonyShortage | Consumption not covered by production plus stock | Logic/Colonies
0x80724 | b[29] | SpecialistCounts | Per-specialty unit/colonist count of the nation; on-the-job training only for 0 (refreshed by FUN_000283f6) | Logic/Colonies
0x77814 | w | PathUnitType | Unit type the pathfinder FUN_0002c7c2 searches for (ships: water in area 1) | Logic/Units
0x77816 | w | PathUniformCost | Every pathfinder step costs 1 (route maps, AI planning) | Logic/Units
0x77818 | w | PathNation | Nation whose borders/enemy units the pathfinder respects; -1 none | Logic/Units
0x810F4 | w | PathCachedX | Target column the 16×16 cost grid was computed for | Logic/Units
0x810F6 | w | PathCachedY | Target row the cost grid was computed for | Logic/Units
0x81306 | w | PathTargetX | Current pathfinder target column | Logic/Units
0x81308 | w | PathTargetY | Current pathfinder target row | Logic/Units
0x8130A | w | PathCost | Cost (thirds) of the last path search, 0 on a cache hit | Logic/Units
0x81510 | w | WaypointRegionX | 4×4 region column of the far go-to waypoint (FUN_0002d784) | Logic/Units
0x81512 | w | WaypointRegionY | 4×4 region row of the far go-to waypoint | Logic/Units
0x81E6C | w | MoveCheckResult | Reason code of the last FUN_00036858 move check (landfall, ship combat, high seas…) | Logic/Units
0x81E6E | w | LandingUnit | Unit a ship would put ashore (landfall codes 2/3) | Logic/Units
0x77D52 | w | EuropeRefit | Set when a ship finished repairs in Europe during upkeep FUN_0003f6ea (opens Europe) | Logic/Units
0x8271C | l | CurrentTribePtr | Tribe record of the native turn/interaction in progress | Logic/Natives
0x82720 | l | CurrentSettlementPtr | Settlement record of the native interaction in progress (also 0x82724/26/28 indices) | Logic/Natives
0x8272A | w[16] | NativeDemand | Per-goods demand weights of the visited settlement (FUN_00058b96 / ProductionWeights) | Logic/Natives
0x8274A | w[16] | NativeSupply | Per-goods supply weights of the visited settlement | Logic/Natives
0x82770 | w[] | NativeRanking | Sorted goods indices (FUN_000136dc stable ascending sort) | Logic/Natives
0x826F8 | w | NearestDistance | Distance found by the last nearest-settlement/colony search | Logic/Natives
0x777F4 | b | RumourCounter | Lost City Rumours explored so far (fountain of youth needs ≥ 4) | Logic/Natives
0x777F5 | b | CibolaCounter | Seven Cities of Cibola found (max 7) | Logic/Natives
0x823EC | b[15×18] | PlacementGrid | Coarse occupancy grid used while placing native settlements (hunk91_start) | Logic/Natives
0x810C0 | w | ContactNation | Foreign nation found next to a tile by FUN_000243bc / FUN_0002450c (−1 none); used by the brave AI's visit/meet (FUN_00064962) | Logic/Natives (NativeContext.ContactNation)
0x76D41 | b | DebugFlags | Bit 1: show native moves to the human (FUN_00056310 sets the unit's visibility bit) | Logic/Natives (NativeContext.ShowNativeMoves)
0x806B4 | w[4] | (Reports +8 array) | Per-nation value; >> 3 is the extra wait before braves visit/head for that nation's colony (FUN_00056310) | Logic/Natives
Unit +0x12 | w | (native) CreatedTurn | Brave: turn it was created / last set out on a visit (age = turn − turn/25 − this) | Logic/Natives
Unit +0x04 bit 3 | b | VisitPending | Brave: friendly visit under way; next think calls FUN_00064962 | Logic/Natives
Unit +0x16 | b | MoveTries | Move-loop try counter (> 20 → moves spent), cleared at the start of each tribe's move loop | Logic/Natives
Tribe +0x2E+2n | w[4] | RaidState | Per European nation: 1 = braves raided, 2 = told to stop (no attacks) | Logic/Natives
0x7A45F | b | GameFlags (low byte) | 1 declared, 2 intervention arrived, 4 intervention hinted, 8 independence won, 0x10 scored, 0x20 force win (debug) | Logic/Politics
0x7A483 | b | DeclarationCentury / KingWives | Year/100 of the declaration; before it, the KINGWIFE counter (FUN_00072afe) | Logic/Politics
0x7A484 | b | DeclarationYear / KingWar | Year%100 of the declaration; before it, the KINGWAR enemy index into @COUNTRIES | Logic/Politics
0x7A49E | w | GameRunning | Cleared when the game ends (FUN_0003fad0), set again by "Keep playing" on SCORED | Logic/Politics
0x7A4A4 | w[4] | KingsWarTurn | Turn the King declared war on each nation (KINGNEWWAR, FUN_000727c0) | Logic/Politics
0x7A4AC | w | RebelPercent | Human Sons of Liberty percentage (score, TOOTORY, tax events) | Logic/Politics
0x7A4AE | w | RefNation | Nation slot used as the Royal Expeditionary Force after the succession (FUN_0003a120) | Logic/Politics
0x7A4B0 | w | InterventionNation | Nation sending the intervention force (FUN_0003b68a / FUN_0003b57e) | Logic/Politics
0x7A4B2 | w | MercenaryNation | Nation offering mercenaries (FUN_0003bf72) | Logic/Politics
0x7A4B4 | w | RebelTenths | Last announced rebel percentage / 10 (REBELUP / REBELDOWN, FUN_0003c178) | Logic/Politics
0x7A4B6 | w[8] | RoyalForce | REF regulars, cavalry, men-o-war, artillery; [4..7] the intervention force | Logic/Politics
0x77D50 | w | ScoringPending | Independence won: the main loop FUN_00038e1e runs the final score and SCORED | Logic/Politics
0x81E74 | w[4] | Mercenaries | Mercenary force on offer (regulars, dragoons, -, artillery) | Logic/Politics
0x8277C | w | EuropeNation | Nation whose Europe screen is open (hunk96 FUN_0006e2c8) | Ui/Screens/Europe
0x82778 | l | EuropeNationPtr | Pointer to that nation's record | Ui/Screens/Europe
0x78E90 | w | EuropeFocus | Focused area (0 market, 1 harbor, 2 bound for, 3 expected soon, 4 docks, 5 buttons) | Ui/Screens/Europe (EuropeViewState.Focus)
0x78E94 | w | EuropeGoods | Selected market goods | Ui/Screens/Europe (EuropeViewState.SelectedGoods)
0x78E98 | w | EuropeShipCount | Ships in port | Ui/Screens/Europe
0x82794 | w | EuropeShip | Selected ship in port | Ui/Screens/Europe (EuropeViewState.SelectedShip)
0x827A2 | w | EuropeDockCount | Units on the dock | Ui/Screens/Europe
0x827A4 | w | EuropeDockUnit | Selected dock unit | Ui/Screens/Europe (EuropeViewState.SelectedDock)
0x827A6 | w | EuropeButton | Pressed button (Recruit / Purchase / Train) | Ui/Screens/Europe
0x82788 | w | EuropeDragArea | Drag source area / state (8 ship from port, 9 ship from sailing window) | Ui/Screens/Europe
0x82790 | w | EuropeDragShip | Dragged ship | Ui/Screens/Europe
0x82792 | w | EuropeDragWindow | Sailing window the ship was dragged from | Ui/Screens/Europe
0x82796 | w | EuropeDragGoods | Dragged goods type | Ui/Screens/Europe
0x8279A | w | EuropeDragSlot | Dragged hold slot | Ui/Screens/Europe
0x8279C | w | EuropeDragFrom | Ship owning the dragged hold | Ui/Screens/Europe
0x8279E | w | EuropeDragAmount | Dragged amount | Ui/Screens/Europe
0x82786 | w | EuropeLoop | Europe screen loop running | Ui/Screens/Europe
0x82704 | w | TransferAmount | Amount from HOWMUCH3/4/5 | Ui/Screens/Europe
0x827A8 | b[4x16] | EuropeBidCache | Last drawn bids (goods + nation × 16; redraw on change, 'U' key values FUN_00037f94) | Ui/Screens/Europe
0x77154 | b[3] | TitleMessageOn | Title message active, mouse button at set time (0x77932), mode (unused) - FUN_00022d38 | Ui/Screens/Europe (EuropeViewState.TitleMessage)
0x8106C | str | TitleMessageText | Text shown in the title strip instead of the status line (FUN_00022dac) | Ui/Screens/Europe
0x810BC | l | TitleMessageExpiry | Tick when the title message is cleared (set + 0x78, FUN_00022d60) | Ui/Screens/Europe (EuropeViewState.TitleTicks)
0x78EBE | w | EuropeLogY | Next log line y in the transaction log | Ui/Screens/Europe

<!-- Logic/NewGame, Ui/Screens/NewGame (start-up flow, hunks 54/55/77) -->
0x7333A | w | LanguageIndex | Language picked by PICKLANGUAGE: 1 ENG, 2 FRE, 3 GER | Ui/NewGame
0x81E1C | w | CustomizeCursor | Customize New World: column under the keyboard cursor | Ui/NewGame
0x79EB6 | w | WorkingBarMax | Working window progress maximum (30) | Ui/NewGame
0x79EB8 | w | WorkingBarValue | Working window progress value (FUN_00026f5e) | Ui/NewGame
0x7802A | str | HallFameAssign | "COLONIZATIONSAVES:HallFame.dat" (0x7803C without the assign) | Ui/NewGame
0x80D50 | l | WoodPanelBitmap | WOODPANL picture shown behind LEADERNAME/NATIONnA/B when the file exists | Ui/NewGame

<!-- Ui/Screens/Woodcuts -->
0x77C6C | w | MapSheetsLoaded | Cleared while a woodcut sheet replaces the map sheets (FUN_00035d06) | Ui/Woodcuts
0x77D56 | w | DemoWoodcut | Demo mode woodcut cycle counter (0x39162) | Ui/Woodcuts
0x77DB4 | w | MusicPending | Track requested by FUN_000394b6 (−1 = pick from mood) | Ui/Woodcuts
0x77DB6 | w | MusicCurrent | Dispatcher code of the playing song | Ui/Woodcuts
0x77DB8 | w | MusicNextMood | Mood restored after the next pick (FUN_000394f2) | Ui/Woodcuts
0x77DBA | w | MusicMood | Mood of the next pick (FUN_000394ea / FUN_000394fa) | Ui/Woodcuts
0x77DBC | w | MusicLastMood | Mood of the last picked song | Ui/Woodcuts
0x77DBE | w | MusicPlayNow | Start a song at the next tick although background music is off | Ui/Woodcuts
0x77DC0 | l | MusicStarted | Tick of the last song start; songs are stopped after 9000 ticks | Ui/Woodcuts
0x77DC4 | w | MusicEnabled | Option bit 4: music codes reach the player (hunk66_start) | Ui/Woodcuts
0x77DC6 | w | BackgroundMusic | Option bit 2: the music ticker always runs | Ui/Woodcuts
0x77DC8 | w | SoundEnabled | Option bit 8: sound effect codes reach the player | Ui/Woodcuts


<!-- Logic/Combat -->
0x7A432 | w | RaidGold | Gold stolen by the last native raid (FUN_00051d84, RAIDGOLD) | Logic/Combat
0x7A8E4 | 14 | TempUnitRecord | Unit type record 23 of the temporary combat units (colony/dwelling defender, fort guns) | Logic/Combat
0x82704 | w | CargoAmount | Also: amount of the last cargo slot captured by FUN_000503b4 (CARGOCAPTURE) | Logic/Combat
0x82708 | w | AttackFlags | Attack modifier flags of the last fight (FUN_00055cb4/FUN_00055dda/FUN_00052b26) | Logic/Combat
0x8270A | w | DefenceFlags | Defence modifier flags of the last fight | Logic/Combat
0x8270C | w | CombatFlags2 | Liberty bonus / partial-move flags of the last fight | Logic/Combat
0x8270E | w | CombatFlags3 | Artillery-in-colony flag of the last fight | Logic/Combat
0x82710 | w | AttackBase | Unmodified attack value of the last FUN_00055cb4 call | Logic/Combat
0x82712 | w | DefenceBase | Unmodified defence value of the last FUN_00055cb4 call | Logic/Combat
0x82714 | w | Ambush | Terrain bonus given to the attacker as ambush bonus by FUN_00055dda | Logic/Combat
0x82718 | w | CargoChoice | Set by FUN_00050e78 when a cargo capture is reported | Logic/Combat
