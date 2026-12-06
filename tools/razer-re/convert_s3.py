# Convert Synapse 3 Tartarus Pro profiles (backup XML) into MooseNet Input profiles (config\pad\*.txt).
import xml.etree.ElementTree as ET, glob, os, re, sys
SRC = sys.argv[1]; DST = sys.argv[2]
SC = {1:'ESC',2:'1',3:'2',4:'3',5:'4',6:'5',7:'6',8:'7',9:'8',10:'9',11:'0',12:'MINUS',13:'EQUALS',14:'BACKSPACE',15:'TAB',16:'Q',17:'W',18:'E',19:'R',20:'T',21:'Y',22:'U',23:'I',24:'O',25:'P',26:'LBRACKET',27:'RBRACKET',28:'ENTER',29:'CTRL',30:'A',31:'S',32:'D',33:'F',34:'G',35:'H',36:'J',37:'K',38:'L',39:'SEMICOLON',40:'QUOTE',41:'GRAVE',42:'SHIFT',43:'BACKSLASH',44:'Z',45:'X',46:'C',47:'V',48:'B',49:'N',50:'M',51:'COMMA',52:'PERIOD',53:'SLASH',54:'RSHIFT',55:'NUMMUL',56:'ALT',57:'SPACE',58:'CAPS',59:'F1',60:'F2',61:'F3',62:'F4',63:'F5',64:'F6',65:'F7',66:'F8',67:'F9',68:'F10',69:'NUMLOCK',70:'SCROLLLOCK',71:'NUM7',72:'NUM8',73:'NUM9',74:'NUMMINUS',75:'NUM4',76:'NUM5',77:'NUM6',78:'NUMPLUS',79:'NUM1',80:'NUM2',81:'NUM3',82:'NUM0',83:'NUMDEL',87:'F11',88:'F12',100:'F13',101:'F14',102:'F15',103:'F16',104:'F17',105:'F18',106:'F19',107:'F20',108:'F21',109:'F22',110:'F23',118:'F24'}
EXT = {28:'NUMENTER',29:'RCTRL',56:'RALT',71:'HOME',72:'UP',73:'PGUP',75:'LEFT',77:'RIGHT',79:'END',80:'DOWN',81:'PGDN',82:'INSERT',83:'DELETE',91:'WIN'}
MOUSE = {'Click':'LMB','LeftClick':'LMB','Menu':'RMB','RightClick':'RMB','ScrollClick':'MMB','Previous':'MB4','Next':'MB5','ScrollUp':'WHEELUP','ScrollDown':'WHEELDOWN'}
def keyname(m):
    kg = m.find('KeyGroup')
    if kg is None:
        mg = m.find('MouseGroup')
        if mg is not None: return MOUSE.get(mg.findtext('MouseAssignment') or '', 'none')
        g = m.findtext('MappingGroup') or ''
        return 'none' if g in ('Disable', '') else None
    ka = kg.find('KeyAssignment'); sc = int(ka.findtext('Scancode') or 0); ext = (ka.findtext('ExtendedKey') or '').lower() == 'true' or any((x.text or '').upper()=='EXTENDED_KEY' for x in kg.iter('Modifier'))
    name = (EXT.get(sc) if ext else None) or SC.get(sc) or ('SC:%02X' % sc)
    mods = [x.text.upper() for x in kg.iter('Modifier') if x.text and x.text.upper()!='EXTENDED_KEY']
    mods = [{'LEFTCTRL':'CTRL','LEFTSHIFT':'SHIFT','LEFTALT':'ALT','RIGHTCTRL':'RCTRL','RIGHTSHIFT':'RSHIFT','RIGHTALT':'RALT','LEFTGUI':'WIN'}.get(x, x) for x in mods]
    return '+'.join(mods + [name])
os.makedirs(DST, exist_ok=True)
names = {}
for p in glob.glob(os.path.join(SRC, '..', 'Profiles', '*.xml')):
    r = ET.parse(p).getroot(); names[r.findtext('ProfileId')] = r.findtext('Name')
GAMES = {'Factorio':'factorio.exe','Satisfactory':'FactoryGame-Win64-Shipping.exe, FactoryGameSteam-Win64-Shipping.exe','Battlefield 2042':'BF2042.exe',
 'HellDivers 2':'helldivers2.exe','No Mans Sky':'NMS.exe','Mindustry':'Mindustry.exe','Hogwarts Legacy':'HogwartsLegacy.exe','Control':'Control_DX12.exe, Control_DX11.exe',
 'MSFS':'FlightSimulator.exe, FlightSimulator2024.exe','Ghost of Tsushima':'GhostOfTsushima.exe','Homeworld 3':'Homeworld3.exe, Homeworld3-Win64-Shipping.exe','Planetary Annihilation':'PA.exe'}
summary = []
for f in sorted(glob.glob(os.path.join(SRC, '*', 'e5f806ed*.xml'))):
    pid = os.path.basename(os.path.dirname(f)); name = names.get(pid, pid)
    r = ET.parse(f).getroot()
    out = ['# Converted from Synapse 3 profile "%s" (%s)' % (name, pid), 'name = %s' % name]
    default = name.upper().endswith('DEFAULT')
    out.append('games = ' + ('' if default else GAMES.get(name, '')) + ('' if default or name in GAMES else '   # TODO add the game exe'))
    if name in GAMES and not default: out[-1] += '   # exe names guessed - verify'
    out += ['actuation = 110', 'release = 80', 'dual_mode = replace']
    km = r.find('KeymapList')
    keymaps = list(km) if km is not None else []
    if not keymaps: continue
    k1 = keymaps[0]; extra = []
    nk = 0
    for m in k1.find('MappingList'):
        it = m.findtext('InputType'); hyper = (m.findtext('IsHyperShift') or '').lower() == 'true'
        if it == 'AnalogInputV2':
            kid = int(m.find('AnalogInputV2').findtext('Id')); act = keyname(m)
            line = '%s%02d = %s' % ('h' if hyper else 'k', kid, act or 'none')
            for am in m.iter('Mapping'):
                if am is m: continue
                if am.findtext('Level') == '2':
                    v = None
                    for ap in m.find('AnalogInputV2').find('Actuations'):
                        if ap.findtext('Level') == '2': v = ap.findtext('Value')
                    a2 = keyname(am)
                    if a2 and a2 != act: line += ' ; dual %s = %s' % (v or '200', a2)
            out.append(line); nk += 1
        elif it == 'DPADInput':
            d = {'BUTTON_UP':'up','BUTTON_DOWN':'down','BUTTON_LEFT':'left','BUTTON_RIGHT':'right'}.get(m.findtext('DPADInput') or '', None)
            if not d: continue
            g = m.findtext('MappingGroup'); act = keyname(m) if g in ('Keyboard','Mouse','Disable') else None
            pre = 'hstick_' if hyper else 'stick_'
            if act: out.append('%s%s = %s' % (pre, d, act))
            else: extra.append('# %s%s was %s in Synapse (virtual joystick axis) - kept as arrow key' % (pre, d, g))
        elif it == 'MouseInput':
            w = {'ScrollUp':'wheel_up','ScrollDown':'wheel_down','ScrollButton':'wheel_click'}.get(m.findtext('MouseInput') or '', None)
            if not w: continue
            out.append('%s%s = %s' % ('h' if hyper else '', w, keyname(m) or 'none'))
        elif it == 'KeyInput' and (m.findtext('.//HID_Id') == '226'):
            g = m.findtext('MappingGroup'); kt = m.findtext('.//KeymapAssignmentType')
            act = 'keymap-cycle' if g == 'Keymap' else ('none' if g == 'Disable' else keyname(m))
            out.append('%sthumb = %s' % ('h' if hyper else '', act or 'ALT'))
    out.append('# --- notes:')
    out += sorted(set(extra))[:40]
    if len(keymaps) > 1: out.append('# Synapse also had keymaps: ' + ', '.join(k.findtext('Name') or '?' for k in keymaps[1:]) + ' (controller/joystick output - needs virtual gamepad, later phase)')
    fn = 'default.txt' if default else re.sub(r'[^a-z0-9]+', '-', name.lower()).strip('-') + '.txt'
    open(os.path.join(DST, fn), 'w', newline='\r\n').write('\n'.join(out) + '\n')
    summary.append('%-28s %-34s keys:%d keymaps:%d' % (name, fn, nk, len(keymaps)))
print('\n'.join(summary))
