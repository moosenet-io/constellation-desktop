#!/usr/bin/env python3
# MooseNet Stream Deck profile generator: builds the "Home" profile (with nested folder pages) for the MooseNet deck host.
# Native keys use net.moosenet.* (DeckNative.cs); existing plugin keys are copied verbatim from the classic Home profile
# (with their Images). Output: <out>/<PROFILE>.sdProfile, ready to copy into %APPDATA%\Elgato\StreamDeck\ProfilesV3.
import json, os, sys, shutil, uuid, copy

SNAP = sys.argv[1]          # live-snapshot ProfilesV3 copy
OUT = sys.argv[2]
PROFILE = '4D005E00-0000-4000-8000-000000001207'
DEVICE = {"Model": "20GAT9901", "UUID": "@(1)[4057/108/CL16L2A04715]"}
CLASSIC = 'DFDA256F-FEE7-4F4C-A4E3-DF19E3A9A29C'
CLASSIC_HOME = '1991145E-9961-4CD8-8EFF-1182F7E73E65'
CLASSIC_PLAYLISTS = '2EB225FB-605F-4928-AEFD-FE6EF7AEB4E0'

def pid(name):  # stable page ids
    return str(uuid.uuid5(uuid.NAMESPACE_URL, 'moosenet-deck/' + name)).upper()

def find_page_dir(prof, page):
    base = os.path.join(SNAP, prof + '.sdProfile', 'Profiles')
    for d in os.listdir(base):
        if d.upper() == page.upper(): return os.path.join(base, d)
    raise SystemExit('missing page ' + page)

def load_actions(prof, page):
    d = find_page_dir(prof, page)
    m = json.load(open(os.path.join(d, 'manifest.json'), encoding='utf-8-sig'))
    acts = {}
    for c in m.get('Controllers', []):
        for k, a in (c.get('Actions') or {}).items(): acts[k] = a
    return d, acts

home_dir, HOME = load_actions(CLASSIC, CLASSIC_HOME)
pl_dir, PLAY = load_actions(CLASSIC, CLASSIC_PLAYLISTS)

def copy_of(src, pos):
    a = copy.deepcopy(src[pos]); a['ActionID'] = str(uuid.uuid4()); return a

def N(uuid_, title='', **settings):
    return {"ActionID": str(uuid.uuid4()), "Name": uuid_, "UUID": uuid_, "Settings": settings, "State": 0, "States": [{"Title": title, "ShowTitle": False}]}

def mode(m): return N('net.moosenet.mode', mode=m)
def scene(s, label=None): return N('net.moosenet.scene', scene=s, **({'label': label} if label else {}))
def folder(page, label, icon, live=''): return N('net.moosenet.folder', page=pid(page), label=label, icon=icon, live=live)
def back(): return N('net.moosenet.back')
def home(): return N('net.moosenet.home')
def status(f): return N('net.moosenet.status', field=f)
def audio(op, ch='Game', step=None):
    s = {'op': op, 'ch': ch}
    if step is not None: s['step'] = step
    return N('net.moosenet.audio', **s)
def label(text, sub='', icon=''): return N('net.moosenet.label', text=text, sub=sub, icon=icon)
def opener(lbl, path, icon='', args=''): return N('net.moosenet.open', label=lbl, path=path, icon=icon, args=args)
def profile(name, lbl, icon, prof_id=''): return N('net.moosenet.profile', name=name, profile=prof_id, label=lbl, icon=icon)
def hotkey(title, vk, ctrl=False, shift=False, alt=False):
    hk = [{"KeyCmd": False, "KeyCtrl": ctrl, "KeyModifiers": (2 if ctrl else 0) | (1 if shift else 0) | (4 if alt else 0), "KeyOption": alt, "KeyShift": shift, "NativeCode": vk, "QTKeyCode": vk, "VKeyCode": vk}]
    for _ in range(3): hk.append({"KeyCmd": False, "KeyCtrl": False, "KeyModifiers": 0, "KeyOption": False, "KeyShift": False, "NativeCode": 146, "QTKeyCode": 33554431, "VKeyCode": -1})
    return {"ActionID": str(uuid.uuid4()), "LinkedTitle": True, "Name": "Hotkey", "Settings": {"Coalesce": True, "Hotkeys": hk},
            "State": 0, "States": [{"Title": title, "TitleAlignment": "middle", "FontSize": 13}], "UUID": "com.elgato.streamdeck.system.hotkey"}

SCENES_A = ['violet-waterline', 'blue-hour', 'glacier-ink', 'ion-lounge', 'prism-slow', 'orchid-shade', 'cobalt-quiet', 'deep-garden',
            'verdant-hush', 'ember-respite', 'sim-flight-calm', 'strategy-colony', 'space-voyage', 'racer-action', 'tide-jellies', 'lane-packets',
            'twin-vortex', 'hex-relay', 'sky-drift', 'orbit-flock', 'bloom-rings', 'ink-current', 'ring-gateway', 'spark-branches']
SCENES_B = ['climbing-worms', 'foam-run', 'opposing-bands', 'slant-mist', 'cinder-lift', 'corner-conduits',
            'wallpaper-afterglow', 'wallpaper-canopy', 'wallpaper-mineral', 'wallpaper-twilight', 'queue-deep', 'build-running', 'build-done', 'game-launch']
CH = ['Master', 'Game', 'Chat', 'Media', 'Browser', 'Aux']

pages = {}   # name -> (title, {pos: action}, needs_images_from)
def page(name, title, keys, images=None): pages[name] = (title, keys, images or [])

# ---------------- HOME: the bridge ----------------
page('home', 'Home', {
    # row 0 - MooseNet core
    '0,0': status('state'), '1,0': mode('normal'), '2,0': mode('game'), '3,0': mode('full'), '4,0': mode('overnight'),
    '5,0': folder('lighting', 'Lighting', 'palette', 'scene'), '6,0': folder('audio', 'Audio', 'media', 'mix'), '7,0': folder('system', 'System', 'sys', 'water'),
    # row 1 - play
    '0,1': folder('flight', 'Flight', 'game', ''), '1,1': folder('rimworld', 'RimWorld', 'gamepad'), '2,1': folder('factorio', 'Factorio', 'build'),
    '3,1': copy_of(HOME, '1,2'), '4,1': copy_of(HOME, '1,3'), '5,1': copy_of(HOME, '0,3'),
    '6,1': folder('games', 'Games', 'stream-deck'), '7,1': N('net.moosenet.spotify.now'),
    # row 2 - work / create / room
    '0,2': folder('work', 'Work', 'dashboard', 'state'), '1,2': folder('comms', 'Comms', 'media'), '2,2': folder('music', 'Music', 'play'),
    '3,2': folder('stream', 'Stream', 'widget'), '4,2': folder('room', 'Room', 'lighting'), '5,2': copy_of(HOME, '6,0'),
    '6,2': N('net.moosenet.scene.step', dir=1), '7,2': status('clock'),
    # row 3 - live strip
    '0,3': audio('channel', 'Game'), '1,3': audio('channel', 'Chat'), '2,3': audio('channel', 'Media'),
    '3,3': audio('mix', step=-0.25), '4,3': audio('mix', step=0.25), '5,3': audio('mic'), '6,3': copy_of(HOME, '5,1'), '7,3': status('battery'),
}, [home_dir])

# ---------------- LIGHTING ----------------
lk = {'0,0': back(), '1,0': N('net.moosenet.scene.step', dir=-1), '2,0': N('net.moosenet.scene.step', dir=1), '3,0': N('net.moosenet.bright', step=-10),
      '4,0': N('net.moosenet.bright', step=10), '5,0': N('net.moosenet.anim'), '6,0': status('scene'), '7,0': folder('scenes2', 'More', 'palette')}
for i, s in enumerate(SCENES_A): lk['%d,%d' % (i % 8, 1 + i // 8)] = scene(s)
page('lighting', 'Lighting', lk)
lk2 = {'0,0': back(), '1,0': label('More scenes', 'canvas + wallpaper', 'palette'), '7,0': home()}
for i, s in enumerate(SCENES_B):
    lk2['%d,%d' % ((i + 2) % 8 if i < 6 else (i - 6) % 8, 0 if i < 6 else 1 + (i - 6) // 8)] = scene(s)
page('scenes2', 'More scenes', lk2)

# ---------------- AUDIO ----------------
ak = {'0,0': back(), '1,0': audio('mixer'), '2,0': audio('mic'), '3,0': audio('mix', step=-0.25), '4,0': audio('mixreset'), '5,0': audio('mix', step=0.25),
      '6,0': status('battery'), '7,0': home(), '6,1': copy_of(HOME, '5,2'), '7,1': copy_of(HOME, '5,1')}
for i, c in enumerate(CH):
    ak['%d,1' % i] = audio('channel', c); ak['%d,2' % i] = audio('up', c); ak['%d,3' % i] = audio('down', c)
ak['6,2'] = copy_of(HOME, '6,1'); ak['7,2'] = folder('music', 'Music', 'play'); ak['6,3'] = folder('comms', 'Comms', 'media'); ak['7,3'] = folder('stream', 'Stream', 'widget')
page('audio', 'Audio', ak, [home_dir])

# ---------------- SYSTEM ----------------
page('system', 'System', {
    '0,0': back(), '1,0': mode('normal'), '2,0': mode('game'), '3,0': mode('full'), '4,0': mode('overnight'), '5,0': status('state'), '6,0': status('clock'), '7,0': home(),
    '0,1': status('water'), '1,1': status('cpu'), '2,1': status('gpu'), '3,1': status('load'), '4,1': status('tdarr'), '5,1': status('build'),
    '6,1': folder('lighting', 'Lighting', 'palette', 'scene'), '7,1': folder('audio', 'Audio', 'media', 'mix'),
    '0,2': opener('MooseNet', r'B:\MooseNet', 'dashboard'), '1,2': opener('Ops logs', r'B:\MooseNet\node\ops\logs', 'queue'),
    '2,2': opener('Task Mgr', 'taskmgr.exe', 'sys'), '3,2': opener('Sound', 'ms-settings:sound', 'media'), '4,2': opener('Display', 'ms-settings:display', 'brightness'),
    '5,2': folder('games', 'Games', 'stream-deck'), '6,2': profile('Classic Home', 'Classic', 'stream-deck', CLASSIC), '7,2': copy_of(HOME, '7,0'),
    '0,3': N('net.moosenet.bright', step=-10), '1,3': N('net.moosenet.bright', step=10), '2,3': N('net.moosenet.anim'),
    '3,3': N('net.moosenet.scene.step', dir=-1), '4,3': N('net.moosenet.scene.step', dir=1), '5,3': scene('overnight-off', 'Lights off'),
}, [home_dir])

# ---------------- WORK ----------------
page('work', 'Work', {
    '0,0': back(), '1,0': label('Work', 'MooseNet node', 'dashboard'), '2,0': status('state'), '3,0': status('build'), '4,0': status('tdarr'), '5,0': status('load'), '6,0': status('clock'), '7,0': home(),
    '0,1': mode('full'), '1,1': mode('normal'), '2,1': mode('overnight'), '3,1': opener('Claude', 'https://claude.ai', 'widget'),
    '4,1': opener('MooseNet', r'B:\MooseNet', 'dashboard'), '5,1': opener('Ops logs', r'B:\MooseNet\node\ops\logs', 'queue'),
    '6,1': scene('lane-packets'), '7,1': scene('hex-relay'),
    '0,2': audio('channel', 'Media'), '1,2': audio('up', 'Media'), '2,2': audio('down', 'Media'), '3,2': audio('mic'),
    '4,2': folder('music', 'Music', 'play'), '5,2': scene('build-running', 'Build mood'), '6,2': scene('queue-deep'), '7,2': scene('cobalt-quiet', 'Focus'),
})

# ---------------- COMMS ----------------
page('comms', 'Comms', {
    '0,0': back(), '1,0': label('Comms', 'Discord + voice', 'media'), '2,0': copy_of(HOME, '5,2'), '3,0': copy_of(HOME, '5,1'), '4,0': copy_of(HOME, '6,1'),
    '5,0': audio('mic'), '7,0': home(),
    '0,1': audio('channel', 'Chat'), '1,1': audio('up', 'Chat'), '2,1': audio('down', 'Chat'), '3,1': audio('mix', step=-0.25), '4,1': audio('mixreset'), '5,1': audio('mix', step=0.25),
    '0,2': audio('channel', 'Game'), '1,2': audio('up', 'Game'), '2,2': audio('down', 'Game'),
}, [home_dir])

# ---------------- MUSIC ----------------
mk = {'0,0': back(), '1,0': N('net.moosenet.spotify.now'), '2,0': copy_of(HOME, '7,2'), '3,0': copy_of(HOME, '7,3'), '4,0': copy_of(HOME, '6,2'),
      '5,0': copy_of(HOME, '6,3'), '6,0': copy_of(HOME, '5,3'), '7,0': home(),
      '0,1': audio('channel', 'Media'), '1,1': audio('up', 'Media'), '2,1': audio('down', 'Media')}
pl = [k for k in sorted(PLAY, key=lambda p: (int(p.split(',')[1]), int(p.split(',')[0]))) if PLAY[k].get('UUID') == 'com.barraider.spotifyplayplaylist']
slots = ['%d,1' % c for c in range(3, 8)] + ['%d,%d' % (c, r) for r in (2, 3) for c in range(8)]
for s_, p_ in zip(slots, pl): mk[s_] = copy_of(PLAY, p_)
page('music', 'Music', mk, [home_dir, pl_dir])

# ---------------- STREAM ----------------
page('stream', 'Stream', {
    '0,0': back(), '1,0': label('Stream', 'Streamlabs', 'widget'), '2,0': copy_of(HOME, '3,3'), '3,0': copy_of(HOME, '4,3'), '4,0': copy_of(HOME, '6,0'), '5,0': audio('mic'), '7,0': home(),
    '0,1': copy_of(HOME, '2,0'), '1,1': copy_of(HOME, '2,1'), '2,1': copy_of(HOME, '2,2'), '3,1': copy_of(HOME, '2,3'),
    '0,2': audio('channel', 'Game'), '1,2': audio('channel', 'Chat'), '2,2': audio('channel', 'Media'), '3,2': audio('mix', step=-0.25), '4,2': audio('mix', step=0.25),
    '5,2': scene('game-launch', 'Hype'),
}, [home_dir])

# ---------------- ROOM (Hue) ----------------
page('room', 'Room', {
    '0,0': back(), '1,0': label('Room', 'Philips Hue', 'lighting'), '3,0': N('net.moosenet.hue.pair'), '7,0': home(),
    '0,1': copy_of(HOME, '4,1'), '1,1': copy_of(HOME, '3,1'), '2,1': copy_of(HOME, '3,2'), '3,1': copy_of(HOME, '3,0'),
    '0,2': copy_of(HOME, '4,0'), '1,2': copy_of(HOME, '5,0'), '2,2': copy_of(HOME, '4,2'),
    '0,3': folder('lighting', 'PC lights', 'palette', 'scene'), '1,3': N('net.moosenet.bright', step=-10), '2,3': N('net.moosenet.bright', step=10),
}, [home_dir])

# ---------------- GAMES ----------------
page('games', 'Games', {
    '0,0': back(), '1,0': label('Games', 'launch + profiles', 'gamepad'), '7,0': home(),
    '0,1': copy_of(HOME, '0,0'), '1,1': copy_of(HOME, '1,0'), '2,1': copy_of(HOME, '1,1'), '3,1': copy_of(HOME, '1,2'), '4,1': copy_of(HOME, '1,3'), '5,1': copy_of(HOME, '0,3'),
    '0,2': folder('flight', 'Flight', 'game'), '1,2': folder('rimworld', 'RimWorld', 'gamepad'), '2,2': folder('factorio', 'Factorio', 'build'),
    '3,2': profile('Factorio Shortcuts', 'Factorio keys', 'keyboard'), '4,2': profile('Helldivers 2 Profile Generator 1.4', 'Helldivers', 'gamepad'),
    '5,2': profile('Numpad', 'Numpad', 'keypad'), '6,2': profile('Classic Home', 'Classic', 'stream-deck', CLASSIC),
    '0,3': mode('game'), '1,3': scene('racer-action'), '2,3': scene('space-voyage'), '3,3': audio('channel', 'Game'), '4,3': audio('mix', step=-0.25), '5,3': audio('mix', step=0.25),
}, [home_dir])

# ---------------- FLIGHT ----------------
page('flight', 'Flight', {
    '0,0': back(), '1,0': label('Flight', 'MSFS', 'game'), '2,0': copy_of(HOME, '0,0'), '3,0': mode('game'), '4,0': scene('sim-flight-calm'), '5,0': scene('sky-drift'), '7,0': home(),
    '0,1': profile('MSFS Main', 'MSFS Main', 'game'), '1,1': profile('PMDG 737', 'PMDG 737', 'game'), '2,1': profile('PLUS PMDG 737', '737 PLUS', 'game'),
    '3,1': profile('CRJ', 'CRJ', 'game'), '4,1': profile('concorde', 'Concorde', 'game'), '5,1': profile('GSX MSFS GUENSELI', 'GSX', 'game'),
    '6,1': profile('WIND & WEATHER', 'Weather', 'water'),
    '0,2': audio('channel', 'Game'), '1,2': audio('up', 'Game'), '2,2': audio('down', 'Game'), '3,2': audio('channel', 'Chat'), '4,2': audio('mic'),
    '5,2': audio('mixer'), '6,2': status('water'), '7,2': status('gpu'),
}, [home_dir])

# ---------------- RIMWORLD ----------------
page('rimworld', 'RimWorld', {
    '0,0': back(), '1,0': label('RimWorld', 'colony', 'gamepad'), '2,0': copy_of(HOME, '1,0'), '3,0': mode('game'), '4,0': scene('strategy-colony'), '5,0': scene('deep-garden'), '7,0': home(),
    '0,1': hotkey('Pause', 0x20), '1,1': hotkey('Speed 1', 0x31), '2,1': hotkey('Speed 2', 0x32), '3,1': hotkey('Speed 3', 0x33),
    '0,2': audio('channel', 'Game'), '1,2': audio('up', 'Game'), '2,2': audio('down', 'Game'), '3,2': audio('channel', 'Media'), '4,2': folder('music', 'Music', 'play'),
    '6,2': status('cpu'), '7,2': status('clock'),
}, [home_dir])

# ---------------- FACTORIO ----------------
page('factorio', 'Factorio', {
    '0,0': back(), '1,0': label('Factorio', 'the factory grows', 'build'), '2,0': copy_of(HOME, '1,1'), '3,0': mode('game'), '4,0': scene('lane-packets'), '5,0': scene('hex-relay'), '7,0': home(),
    '0,1': profile('Factorio Shortcuts', 'Shortcuts', 'keyboard'),
    '0,2': audio('channel', 'Game'), '1,2': audio('up', 'Game'), '2,2': audio('down', 'Game'), '3,2': audio('channel', 'Media'), '4,2': folder('music', 'Music', 'play'),
    '6,2': status('cpu'), '7,2': status('clock'),
}, [home_dir])


# ================= v2: Hue + Spotify + desk output (appended to gen_deck.py; later page() calls override earlier ones) =================
def hue(op, target='g-1', value='', label=''): return N('net.moosenet.hue', op=op, target=target, value=value, label=label)
def sp(op, **kw): kw['op'] = op; return N('net.moosenet.spotify', **kw)
def out(v): return N('net.moosenet.audio', op='out', value=v, ch='Game')

COLS = [('Red', '#FF1E1E'), ('Orange', '#FF7A00'), ('Amber', '#FFB300'), ('Yellow', '#FFE600'), ('Lime', '#9CFF00'), ('Green', '#00E05A'), ('Teal', '#00D9B5'), ('Cyan', '#00E5FF'),
        ('Sky', '#3AA0FF'), ('Blue', '#2040FF'), ('Indigo', '#4B2BFF'), ('Violet', '#934BFF'), ('Purple', '#C02BFF'), ('Magenta', '#FF2BD6'), ('Pink', '#FF5C9E'), ('Rose', '#FF2E63')]
WHITES = [('Candle', '2000'), ('Warm', '2700'), ('Soft', '3000'), ('Neutral', '4000'), ('Cool', '5000'), ('Daylight', '6500')]
LR_LIGHTS = [('13', 'Tall 2'), ('12', 'Tall 1'), ('11', 'Standing'), ('10', 'Signature'), ('9', 'Candle')]
BR_LIGHTS = [('7', 'Bedside 1'), ('8', 'Bedside 2')]
LR_SCENES = ['Q88VWpn0L4Y1Zw-', 'LknRhebJb8KbYmsF', 'o1CVXhaF0E4OBBc', 'o44RVQsSZGW74wW', '2iDbVlEEkEz70uNK', 'DeaoyNUOBXhFoIu', 'Ht1-zU4v1Kno1i8', 'Jqsk1R5CCRkrc4Oh',
             'GLooz127w-owEcO', 'wMbhFgHS48oJDIx7', 'IIVKkAdI97Lmf86', '-Y4NdMH-RqAGRdD', 'UUcZWI63WYlBUJv', 'ML9b0bJmmFC6GAI', 'W8Mywhl6OpPHjXNd', '9O7Lc1ns0YkbDG6']
BR_SCENES = ['rT6crJjh-Fn5OmD', 'QXAgyBnBGpk3VZG', 'jmwebMLHdY4rgT-', 'Svcy3Rw0NO4CNLO', 'TduijzXsR4jS1Pc', 'wTAiFKg7PtWJpDV', 'nnYOhRp-B0mtTLm', 'sMGNAoEhbayNqXcT', 'Mzw9bMk2h2vMHQo']
MOODS = ['aurora', 'sunset', 'ocean', 'neon', 'forest', 'ember', 'galaxy', 'cyberpunk', 'holiday', 'halloween', 'valentine', 'colony']
ROUTINES = [('wake', 'Wake up'), ('winddown', 'Wind down'), ('movie', 'Movie'), ('focus', 'Focus'), ('party', 'Party'), ('candle', 'Candlelight'),
            ('storm', 'Thunderstorm'), ('circadian', 'Circadian'), ('sunset', 'Sunset'), ('goodnight', 'Goodnight'), ('away', 'Away')]

# ---------------- ROOM (Hue hub) ----------------
page('room', 'Room', {
    '0,0': back(), '1,0': N('net.moosenet.hue.pair'), '2,0': hue('allon', 'all'), '3,0': hue('alloff', 'all'), '4,0': hue('sync', 'all', label='Sync PC'),
    '5,0': folder('hue-routines', 'Routines', 'moon'), '6,0': folder('hue-moods', 'Moods', 'palette'), '7,0': home(),
    '0,1': hue('toggle', 'g-1'), '1,1': hue('bri', 'g-1', '-15'), '2,1': hue('bri', 'g-1', '15'), '3,1': folder('hue-living', 'Living room', 'lighting'),
    '4,1': hue('toggle', 'g-2'), '5,1': hue('bri', 'g-2', '-15'), '6,1': hue('bri', 'g-2', '15'), '7,1': folder('hue-bedroom', 'Bedroom', 'moon'),
    '0,2': folder('hue-bulbs', 'Bulbs', 'lighting'), '1,2': folder('hue-colours', 'Colours', 'palette'), '2,2': hue('random', 'all', label='Shuffle'), '3,2': hue('effect', 'all'),
    '4,2': hue('routine', 'all', 'movie', 'Movie'), '5,2': hue('routine', 'all', 'candle', 'Candlelight'), '6,2': hue('routine', 'all', 'winddown', 'Wind down'), '7,2': folder('hue-classic', 'Classic Hue', 'stream-deck'),
    '0,3': hue('scene', 'g-1', 'Q88VWpn0L4Y1Zw-'), '1,3': hue('scene', 'g-1', 'LknRhebJb8KbYmsF'), '2,3': hue('scene', 'g-1', 'o1CVXhaF0E4OBBc'), '3,3': hue('scene', 'g-1', 'o44RVQsSZGW74wW'),
    '4,3': hue('scene', 'g-1', 'DeaoyNUOBXhFoIu'), '5,3': hue('scene', 'g-1', 'Jqsk1R5CCRkrc4Oh'), '6,3': hue('scene', 'g-2', 'QXAgyBnBGpk3VZG'), '7,3': hue('scene', 'g-2', 'Mzw9bMk2h2vMHQo'),
})
page('hue-classic', 'Classic Hue', {
    '0,0': back(), '1,0': label('Classic', 'original Hue keys', 'lighting'), '7,0': home(),
    '0,1': copy_of(HOME, '4,1'), '1,1': copy_of(HOME, '3,1'), '2,1': copy_of(HOME, '3,2'), '3,1': copy_of(HOME, '3,0'), '0,2': copy_of(HOME, '4,0'), '1,2': copy_of(HOME, '5,0'), '2,2': copy_of(HOME, '4,2'),
}, [home_dir])
def room_page(name, title, g, lights, scenes, extra):
    k = {'0,0': back(), '1,0': hue('toggle', g), '2,0': hue('bri', g, '-15'), '3,0': hue('bri', g, '15'), '4,0': hue('briset', g, '10'), '5,0': hue('briset', g, '50'), '6,0': hue('briset', g, '100'), '7,0': home()}
    for i, (lid, nm) in enumerate(lights): k['%d,1' % i] = hue('toggle', 'l-' + lid, label=nm)
    for i, (key_, act) in enumerate(extra): k[key_] = act
    slots = ['%d,%d' % (c, r) for r in (2, 3) for c in range(8)]
    for s_, sid in zip(slots, scenes): k[s_] = hue('scene', g, sid)
    page(name, title, k)
room_page('hue-living', 'Living room', 'g-1', LR_LIGHTS, LR_SCENES,
          [('5,1', hue('effect', 'g-1')), ('6,1', hue('random', 'g-1', label='Shuffle')), ('7,1', folder('hue-bulbs', 'Bulbs', 'lighting'))])
room_page('hue-bedroom', 'Bedroom', 'g-2', BR_LIGHTS, BR_SCENES,
          [('2,1', hue('routine', 'g-2', 'wake', 'Wake up')), ('3,1', hue('routine', 'all', 'winddown', 'Wind down')), ('4,1', hue('ct', 'g-2', '2000', 'Candle')),
           ('5,1', hue('ct', 'g-2', '2700', 'Warm')), ('6,1', hue('mood', 'g-2', 'valentine')), ('7,1', folder('hue-bulbs', 'Bulbs', 'lighting'))])
# bulbs overview + one page per bulb
bk = {'0,0': back(), '1,0': label('Bulbs', 'tap = on/off', 'lighting'), '7,0': home()}
allb = LR_LIGHTS + BR_LIGHTS
for i, (lid, nm) in enumerate(allb):
    bk['%d,1' % i] = hue('toggle', 'l-' + lid, label=nm); bk['%d,2' % i] = folder('bulb-' + lid, nm, 'lighting'); bk['%d,3' % i] = hue('alert', 'l-' + lid)
page('hue-bulbs', 'Bulbs', bk)
for lid, nm in allb:
    k = {'0,0': back(), '1,0': hue('toggle', 'l-' + lid, label=nm), '2,0': hue('bri', 'l-' + lid, '-15'), '3,0': hue('bri', 'l-' + lid, '15'), '4,0': hue('briset', 'l-' + lid, '25'),
         '5,0': hue('briset', 'l-' + lid, '100'), '6,0': hue('alert', 'l-' + lid), '7,0': home()}
    for i, (cn, hx) in enumerate(COLS): k['%d,%d' % (i % 8, 1 + i // 8)] = hue('color', 'l-' + lid, hx, cn)
    for i, (wn, kv) in enumerate(WHITES): k['%d,3' % i] = hue('ct', 'l-' + lid, kv, wn)
    k['6,3'] = hue('effect', 'l-' + lid); k['7,3'] = hue('random', 'l-' + lid, label='Surprise')
    page('bulb-' + lid, nm, k)
ck = {'0,0': back(), '1,0': label('Colours', 'whole home', 'palette'), '2,0': hue('bri', 'all', '-15'), '3,0': hue('bri', 'all', '15'), '4,0': hue('random', 'all', label='Shuffle'), '5,0': hue('effect', 'all'), '7,0': home()}
for i, (cn, hx) in enumerate(COLS): ck['%d,%d' % (i % 8, 1 + i // 8)] = hue('color', 'all', hx, cn)
for i, (wn, kv) in enumerate(WHITES): ck['%d,3' % i] = hue('ct', 'all', kv, wn)
ck['6,3'] = hue('routine', 'all', 'circadian', 'Circadian'); ck['7,3'] = hue('sync', 'all', label='Sync PC')
page('hue-colours', 'Colours', ck)
mk2 = {'0,0': back(), '1,0': label('Moods', 'colours across bulbs', 'palette'), '2,0': hue('mood', 'all', 'pc', 'PC scene'), '3,0': hue('sync', 'all', label='Sync PC'), '4,0': hue('random', 'all', label='Shuffle'), '7,0': home()}
for i, m in enumerate(MOODS): mk2['%d,%d' % (i % 8, 1 + i // 8)] = hue('mood', 'all', m)
for i, m in enumerate(MOODS[:4]): mk2['%d,3' % (4 + i)] = hue('mood', 'g-1', m, 'LR ' + m)
page('hue-moods', 'Moods', mk2)
rk = {'0,0': back(), '1,0': label('Routines', 'tap again to stop', 'moon'), '7,0': home()}
for i, (rn, rl) in enumerate(ROUTINES): rk['%d,%d' % (i % 8, 1 + i // 8)] = hue('routine', 'all', rn, rl)
rk['3,2'] = hue('sync', 'all', label='Sync PC'); rk['4,2'] = sp('sleep', min='30', lights='1'); rk['5,2'] = sp('sleep', min='60', lights='1')
rk['0,3'] = scene('ember-respite', 'PC: Ember'); rk['1,3'] = scene('violet-waterline', 'PC: Violet'); rk['2,3'] = scene('overnight-off', 'PC: Off'); rk['3,3'] = mode('overnight')
page('hue-routines', 'Routines', rk)

# ---------------- MUSIC (Spotify hub) ----------------
page('music', 'Music', {
    '0,0': back(), '1,0': sp('seekback'), '2,0': sp('prev'), '3,0': sp('play'), '4,0': sp('next'), '5,0': sp('seekfwd'), '6,0': sp('like'), '7,0': home(),
    '0,1': sp('art', tx='0', ty='0', tw='4', th='2'), '1,1': sp('art', tx='1', ty='0', tw='4', th='2'), '2,1': sp('art', tx='2', ty='0', tw='4', th='2'), '3,1': sp('art', tx='3', ty='0', tw='4', th='2'),
    '0,2': sp('art', tx='0', ty='1', tw='4', th='2'), '1,2': sp('art', tx='1', ty='1', tw='4', th='2'), '2,2': sp('art', tx='2', ty='1', tw='4', th='2'), '3,2': sp('art', tx='3', ty='1', tw='4', th='2'),
    '4,1': sp('title'), '5,1': sp('artistname'), '6,1': sp('progress'), '7,1': sp('upnext'),
    '4,2': sp('voldown'), '5,2': sp('volup'), '6,2': sp('shuffle'), '7,2': sp('repeat'),
    '0,3': folder('sp-mine', 'My playlists', 'play'), '1,3': folder('sp-followed', 'Spotify mixes', 'media'), '2,3': folder('sp-moods', 'Moods', 'palette'), '3,3': folder('sp-holidays', 'Holidays', 'moon'),
    '4,3': folder('sp-foryou', 'For you', 'dashboard'), '5,3': folder('sp-viz', 'Visualizer', 'rgb'), '6,3': folder('sp-sleep', 'Sleep', 'moon'), '7,3': folder('sp-more', 'More', 'settings'),
})
def list_page(name, title, lst, lbl):
    k = {'0,0': back(), '1,0': sp('pageinfo', list=lst, label=lbl), '2,0': sp('page', list=lst, dir='-1'), '3,0': sp('page', list=lst, dir='1'), '4,0': sp('now'), '5,0': sp('next'), '6,0': sp('shuffle'), '7,0': home()}
    for i in range(24): k['%d,%d' % (i % 8, 1 + i // 8)] = sp('slot', list=lst, index=str(i))
    page(name, title, k)
list_page('sp-mine', 'My playlists', 'mine', 'My playlists')
list_page('sp-followed', 'Spotify mixes', 'followed', 'Saved + Spotify')
list_page('sp-recent', 'Recently played', 'recent', 'Recent')
list_page('sp-artists', 'Top artists', 'artists', 'Top artists')
page('sp-foryou', 'For you', {
    '0,0': back(), '1,0': sp('top', range='short_term'), '2,0': sp('top', range='medium_term'), '3,0': sp('top', range='long_term'), '4,0': sp('liked'),
    '5,0': folder('sp-recent', 'Recent', 'queue'), '6,0': folder('sp-artists', 'Top artists', 'media'), '7,0': home(),
    '0,1': sp('artist'), '1,1': sp('album'), '2,1': sp('bookmark'), '3,1': sp('like'), '4,1': sp('albumlights'), '5,1': sp('now'), '6,1': sp('upnext'), '7,1': sp('device'),
    **{'%d,%d' % (i % 8, 2 + i // 8): sp('slot', list='recent', index=str(i)) for i in range(16)},
})
VIBES = [('Focus', 'deep focus', 'cobalt-quiet', 'ocean', '◎'), ('Chill', 'chill vibes', 'violet-waterline', 'aurora', '≈'), ('Night Drive', 'night drive synthwave', 'ion-lounge', 'cyberpunk', '☾'),
         ('Trance', 'uplifting trance', 'space-voyage', 'galaxy', '✦'), ('Progressive', 'progressive house', 'prism-slow', 'neon', '▲'), ('Melodic Techno', 'melodic techno', 'twin-vortex', 'galaxy', '◈'),
         ('Dark Techno', 'dark techno', 'cinder-lift', 'ember', '◆'), ('Deep House', 'deep house', 'blue-hour', 'ocean', '◐'), ('Synthwave', 'synthwave', 'racer-action', 'cyberpunk', '▣'),
         ('Lo-fi', 'lofi beats', 'ember-respite', 'ember', '☕'), ('Ambient', 'ambient', 'slant-mist', 'aurora', '∿'), ('Rainy Day', 'rainy day', 'glacier-ink', 'ocean', '☂'),
         ('Gaming', 'gaming music', 'racer-action', 'neon', '◉'), ('Coding', 'coding music', 'lane-packets', 'neon', '⌘'), ('Workout', 'workout', 'game-launch', 'sunset', 'ϟ'),
         ('Euphoric', 'euphoric', 'bloom-rings', 'valentine', '✺'), ('Cinematic', 'epic cinematic', 'space-voyage', 'galaxy', '◭'), ('Sunday', 'sunday morning', 'verdant-hush', 'forest', '☼'),
         ('Dinner', 'dinner jazz', 'ember-respite', 'sunset', '♨'), ('Sleep', 'sleep', 'cobalt-quiet', 'ocean', '☁'), ('Cosmic', 'space ambient', 'orbit-flock', 'galaxy', '✧'),
         ('Liquid DnB', 'liquid drum and bass', 'spark-branches', 'neon', '♒'), ('Indie', 'indie chill', 'deep-garden', 'forest', '♪'), ('Classical', 'classical focus', 'cobalt-quiet', 'ocean', '𝄞')]
vk = {'0,0': back(), '1,0': label('Moods', 'music + lights + room', 'palette'), '2,0': sp('now'), '3,0': sp('next'), '4,0': sp('albumlights'), '5,0': hue('sync', 'all', label='Sync PC'), '6,0': sp('like'), '7,0': home()}
for i, (lb, q, sc, hm, ic) in enumerate(VIBES): vk['%d,%d' % (i % 8, 1 + i // 8)] = sp('vibe', label=lb, q=q, scene=sc, hue=hm, icon=ic, sub='music · PC · Hue')
page('sp-moods', 'Music moods', vk)
HOLS = [('Christmas', 'christmas hits', 'ember-respite', 'holiday', '❄'), ('Xmas Classics', 'christmas classics', 'ember-respite', 'holiday', '★'), ('Lo-fi Xmas', 'lofi christmas', 'glacier-ink', 'holiday', '☃'),
        ('Xmas Jazz', 'christmas jazz', 'ember-respite', 'ember', '♫'), ('Winter', 'winter chill', 'glacier-ink', 'ocean', '❅'), ('New Year', 'new years eve party', 'bloom-rings', 'neon', '✺'),
        ('Valentine', 'valentines day love songs', 'orchid-shade', 'valentine', '♥'), ('St Patrick', 'st patricks day', 'verdant-hush', 'forest', '☘'), ('Spring', 'spring vibes', 'deep-garden', 'forest', '✿'),
        ('Summer', 'summer hits', 'tide-jellies', 'sunset', '☀'), ('July 4th', '4th of july', 'bloom-rings', 'neon', '✦'), ('Halloween', 'halloween party', 'cinder-lift', 'halloween', '☠'),
        ('Spooky', 'dark ambient halloween', 'ink-current', 'halloween', '⚰'), ('Autumn', 'autumn acoustic', 'ember-respite', 'ember', '❦'), ('Thanksgiving', 'thanksgiving', 'ember-respite', 'ember', '♨'),
        ('Lunar NY', 'lunar new year', 'ember-respite', 'holiday', '✹')]
hk = {'0,0': back(), '1,0': label('Holidays', 'music + lights + room', 'moon'), '2,0': sp('now'), '3,0': sp('next'), '4,0': hue('mood', 'all', 'holiday', 'Hue festive'), '5,0': hue('mood', 'all', 'halloween', 'Hue spooky'), '6,0': hue('mood', 'all', 'valentine', 'Hue love'), '7,0': home()}
for i, (lb, q, sc, hm, ic) in enumerate(HOLS): hk['%d,%d' % (i % 8, 1 + i // 8)] = sp('vibe', label=lb, q=q, scene=sc, hue=hm, icon=ic, sub='music · PC · Hue')
for i, (lb, q, sc, hm, ic) in enumerate(HOLS[:8]): hk['%d,3' % i] = sp('vibe', label=lb + ' 2', q=q, scene=sc, hue=hm, icon=ic, pick='1', sub='another mix')
page('sp-holidays', 'Holidays', hk)
vz = {'0,0': back()}
for i in range(1, 32): vz['%d,%d' % (i % 8, i // 8)] = sp('viz', index=str(i))
page('sp-viz', 'Visualizer', vz)
page('sp-sleep', 'Sleep', {
    '0,0': back(), '1,0': label('Sleep timer', 'pauses Spotify', 'moon'), '7,0': home(),
    '0,1': sp('sleep', min='15'), '1,1': sp('sleep', min='30'), '2,1': sp('sleep', min='45'), '3,1': sp('sleep', min='60'), '4,1': sp('sleep', min='90'), '5,1': sp('sleep', min='0'),
    '0,2': sp('sleep', min='30', lights='1'), '1,2': sp('sleep', min='60', lights='1'), '2,2': hue('routine', 'all', 'winddown', 'Wind down'), '3,2': hue('routine', 'all', 'goodnight', 'Goodnight'),
    '0,3': sp('vibe', label='Sleep', q='sleep', scene='cobalt-quiet', hue='ocean', icon='☁'), '1,3': sp('vibe', label='Rain sounds', q='rain sounds sleep', scene='glacier-ink', hue='ocean', icon='☂'), '2,3': sp('voldown'), '3,3': sp('volup'),
})
page('sp-more', 'More', {
    '0,0': back(), '1,0': sp('device'), '2,0': sp('bookmark'), '3,0': sp('artist'), '4,0': sp('album'), '5,0': sp('albumlights'), '6,0': sp('relink'), '7,0': home(),
    '0,1': out('headset'), '1,1': out('speakers'), '2,1': out('split'), '3,1': audio('channel', 'Media'), '4,1': audio('up', 'Media'), '5,1': audio('down', 'Media'), '6,1': sp('mute'), '7,1': audio('mixer'),
    '0,2': copy_of(HOME, '7,2'), '1,2': copy_of(HOME, '7,3'), '2,2': copy_of(HOME, '6,2'), '3,2': copy_of(HOME, '6,3'), '4,2': copy_of(HOME, '5,3'),
}, [home_dir])
# Home + Audio: desk output keys
pages['home'][1]['7,3'] = out('toggle')
ak2 = pages['audio'][1]; ak2['6,2'] = out('headset'); ak2['7,2'] = out('speakers'); ak2['6,3'] = out('split'); ak2['7,3'] = folder('music', 'Music', 'play')
pages['games'][1]['6,3'] = out('toggle')


# ================= v3: Streamlabs (net.moosenet.stream) =================
def st(op, **kw): kw['op'] = op; return N('net.moosenet.stream', **kw)
def scn(name, label=None): return st('scene', scene=name, **({'label': label} if label else {}))
page('stream', 'Stream', {
    '0,0': back(), '1,0': st('status'), '2,0': st('live'), '3,0': st('record'), '4,0': st('replay'), '5,0': st('studio'), '6,0': st('transition'), '7,0': home(),
    '0,1': scn('Starting Soon'), '1,1': scn('MSFS Gameplay'), '2,1': scn('MSFS Cam Off'), '3,1': scn('Factorio Gameplay'), '4,1': scn('Factorio Cam Off'), '5,1': scn('RimWorld Gameplay'), '6,1': scn('RimWorld Cam Off'), '7,1': scn('Just Chatting'),
    '0,2': scn('Be Right Back'), '1,2': scn('Ending'), '2,2': st('mute', source='Mic/Aux', label='Stream mic'), '3,2': st('mute', source='Desktop Audio', label='Desktop audio'),
    '4,2': folder('stream-msfs', 'MSFS show', 'game'), '5,2': folder('stream-factorio', 'Factorio show', 'build'), '6,2': folder('stream-rimworld', 'RimWorld show', 'gamepad'), '7,2': folder('stream-setup', 'Setup', 'settings'),
    '0,3': audio('mic'), '1,3': audio('channel', 'Game'), '2,3': audio('channel', 'Chat'), '3,3': audio('channel', 'Media'), '4,3': sp('now'), '5,3': scene('game-launch', 'Hype lights'),
    '6,3': copy_of(HOME, '6,0'), '7,3': out('toggle'),
}, [home_dir])
def show(name, title, game, sc_live, sc_off, pc_scene, pc_scene2, hue_mood, vibe):
    page(name, title, {
        '0,0': back(), '1,0': st('status'), '2,0': st('live'), '3,0': st('record'), '4,0': st('replay'), '5,0': mode('game'), '6,0': st('transition'), '7,0': home(),
        '0,1': scn('Starting Soon'), '1,1': scn(sc_live, 'Gameplay'), '2,1': scn(sc_off, 'Cam off'), '3,1': scn('Just Chatting'), '4,1': scn('Be Right Back'), '5,1': scn('Ending'),
        '6,1': st('mute', source='Mic/Aux', label='Stream mic'), '7,1': st('mute', source='Desktop Audio', label='Desktop'),
        '0,2': scene(pc_scene), '1,2': scene(pc_scene2), '2,2': hue('mood', 'all', hue_mood, 'Room ' + hue_mood), '3,2': hue('routine', 'all', 'movie', 'Room dim'),
        '4,2': sp('vibe', label=vibe[0], q=vibe[1], scene=pc_scene, hue=hue_mood, icon=vibe[2], sub='stream music'), '5,2': sp('now'), '6,2': sp('next'), '7,2': st('overlay', page='frame-' + game + '.html', label='Preview'),
        '0,3': audio('mic'), '1,3': audio('channel', 'Game'), '2,3': audio('up', 'Game'), '3,3': audio('down', 'Game'), '4,3': audio('channel', 'Chat'), '5,3': audio('channel', 'Media'), '6,3': copy_of(HOME, '6,0'), '7,3': out('toggle'),
    }, [home_dir])
show('stream-msfs', 'MSFS show', 'msfs', 'MSFS Gameplay', 'MSFS Cam Off', 'sim-flight-calm', 'sky-drift', 'ocean', ('Flight music', 'flight sim ambient', '✈'))
show('stream-factorio', 'Factorio show', 'factorio', 'Factorio Gameplay', 'Factorio Cam Off', 'lane-packets', 'hex-relay', 'ember', ('Factory beats', 'factorio soundtrack electronic', '⚙'))
show('stream-rimworld', 'RimWorld show', 'rimworld', 'RimWorld Gameplay', 'RimWorld Cam Off', 'strategy-colony', 'deep-garden', 'colony', ('Colony music', 'rimworld soundtrack', '♜'))
page('stream-setup', 'Stream setup', {
    '0,0': back(), '1,0': st('connect'), '2,0': st('launch'), '3,0': st('build'), '4,0': st('collection', name='MooseNet Live'), '5,0': st('collection', name='MSFS + Rimworld'), '6,0': st('studio'), '7,0': home(),
    '0,1': st('overlay', page='starting.html?min=5', label='Starting'), '1,1': st('overlay', page='brb.html', label='BRB'), '2,1': st('overlay', page='ending.html', label='Ending'),
    '3,1': st('overlay', page='frame-msfs.html', label='MSFS frame'), '4,1': st('overlay', page='frame-factorio.html', label='Factorio frame'), '5,1': st('overlay', page='frame-rimworld.html', label='RimWorld frame'),
    '6,1': st('overlay', page='nowplaying.html', label='Now playing'), '7,1': st('overlay', page='pcstats.html', label='PC stats'),
    '0,2': copy_of(HOME, '2,0'), '1,2': copy_of(HOME, '2,1'), '2,2': copy_of(HOME, '2,2'), '3,2': copy_of(HOME, '2,3'), '4,2': copy_of(HOME, '3,3'), '5,2': copy_of(HOME, '4,3'),
    '0,3': label('Classic', 'old Streamlabs keys (row 3)', 'widget'),
}, [home_dir])
pages['games'][1]['7,1'] = folder('stream', 'Stream', 'widget')


# ================= v4: stream-safe music (StreamBeats) =================
SAFE = [('Lofi', 'StreamBeats lofi', 'ember-respite'), ('Chillhop', 'StreamBeats chillhop', 'violet-waterline'), ('Synthwave', 'StreamBeats synthwave', 'racer-action'), ('Electronic', 'StreamBeats electronic', 'lane-packets'),
        ('Ambient', 'StreamBeats ambient', 'slant-mist'), ('Orchestral', 'StreamBeats orchestral epic', 'space-voyage'), ('Hip-hop', 'StreamBeats hip hop', 'cinder-lift'), ('Jazz', 'StreamBeats jazz', 'ember-respite'),
        ('Rock', 'StreamBeats rock', 'game-launch'), ('Chill', 'StreamBeats chill', 'blue-hour'), ('Dubstep', 'StreamBeats dubstep', 'spark-branches'), ('Funk', 'StreamBeats funk', 'bloom-rings'),
        ('Acoustic', 'StreamBeats acoustic', 'deep-garden'), ('Retro', 'StreamBeats retro chiptune', 'hex-relay'), ('Holiday', 'StreamBeats christmas', 'ember-respite'), ('Spooky', 'StreamBeats halloween', 'cinder-lift')]
sk = {'0,0': back(), '1,0': sp('safe'), '2,0': sp('now'), '3,0': sp('next'), '4,0': sp('like'), '5,0': st('status'), '6,0': folder('music', 'Music', 'play'), '7,0': home()}
for i, (lb, q, sc) in enumerate(SAFE): sk['%d,%d' % (i % 8, 1 + i // 8)] = sp('safeplay', label=lb, q=q, scene=sc)
sk['0,3'] = audio('channel', 'Media'); sk['1,3'] = audio('up', 'Media'); sk['2,3'] = audio('down', 'Media'); sk['3,3'] = st('mute', source='Desktop Audio', label='Desktop'); sk['4,3'] = st('live'); sk['5,3'] = st('record'); sk['6,3'] = sp('voldown'); sk['7,3'] = sp('volup')
page('safe-music', 'Safe music', sk)
# stream pages: safe-music folder + safe vibes on the per-game show pages
pages['stream'][1]['5,3'] = folder('safe-music', 'Safe music', 'play')
pages['stream'][1]['4,3'] = sp('safe')
for pg, q, sc in (('stream-msfs', 'StreamBeats ambient', 'sim-flight-calm'), ('stream-factorio', 'StreamBeats electronic', 'lane-packets'), ('stream-rimworld', 'StreamBeats acoustic', 'strategy-colony')):
    pages[pg][1]['4,2'] = sp('safeplay', label='Safe music', q=q, scene=sc); pages[pg][1]['7,2'] = folder('safe-music', 'Safe music', 'play')
pages['music'][1]['7,3'] = folder('safe-music', 'Safe music', 'play')


# ================= v5: Concorde flight show =================
page('concorde', 'Concorde show', {
    '0,0': back(), '1,0': st('status'), '2,0': st('live'), '3,0': st('director'), '4,0': st('phase'), '5,0': st('simbrief'), '6,0': st('cabin'), '7,0': home(),
    '0,1': scn('Concorde Pre-Show', 'Pre-show'), '1,1': scn('Concorde Briefing', 'Briefing'), '2,1': scn('Concorde Board', 'Board'), '3,1': scn('Concorde Gate', 'Gate'),
    '4,1': scn('Concorde History', 'Flight log'), '5,1': scn('Concorde Aircraft', 'Aircraft'), '6,1': scn('Concorde Prep', 'Prep'), '7,1': scn('Concorde Departure', 'Departure'),
    '0,2': scn('Concorde Cruise', 'Cruise'), '1,2': scn('Concorde Cabin', 'Cabin'), '2,2': scn('Concorde Arrival', 'Arrival'), '3,2': scn('Concorde Sign-off', 'Sign-off'),
    '4,2': scn('Be Right Back'), '5,2': sp('safeplay', label='Safe music', q='StreamBeats ambient', scene='sim-flight-calm'), '6,2': st('mute', source='Mic/Aux', label='Stream mic'), '7,2': st('concorde'),
    '0,3': audio('mic'), '1,3': audio('channel', 'Game'), '2,3': audio('up', 'Game'), '3,3': audio('down', 'Game'), '4,3': audio('channel', 'Chat'), '5,3': sp('now'), '6,3': st('overlay', page='concorde/preshow.html?sample=1', label='Preview'), '7,3': out('toggle'),
}, [home_dir])
pages['stream-msfs'][1]['5,1'] = folder('concorde', 'Concorde show', 'game')
pages['stream'][1]['1,2'] = folder('concorde', 'Concorde show', 'game')


# ================= v6: Concorde flight deck + GSX =================
def sim(label, glyph, ev=None, state='', sub='', lvar=None, value=None, lvar2=None, value2=None):
    kw = {'label': label, 'glyph': glyph, 'state': state, 'sub': sub}
    if ev: kw['ev'] = ev
    if lvar: kw['lvar'] = lvar; kw['value'] = str(value if value is not None else 1)
    if lvar2: kw['lvar2'] = lvar2; kw['value2'] = str(value2 if value2 is not None else 0)
    return st('sim', **kw)
page('flightdeck', 'Flight deck', {
    '0,0': back(), '1,0': st('phase'), '2,0': sim('Parking brake', 'Ⓟ', 'PARKING_BRAKES', 'parking_brake'), '3,0': sim('Gear', '⚙', 'GEAR_TOGGLE', 'gear_down'),
    '4,0': sim('Nose / visor ▲', '△', 'FLAPS_DECR', 'flaps_index'), '5,0': sim('Nose / visor ▼', '▽', 'FLAPS_INCR', 'flaps_index'), '6,0': sim('Autopilot', 'A', 'AP_MASTER', 'ap_master'), '7,0': home(),
    '0,1': sim('Landing lights', '☀', 'LANDING_LIGHTS_TOGGLE', 'lights.landing'), '1,1': sim('Taxi lights', '◐', 'TOGGLE_TAXI_LIGHTS', 'lights.taxi'), '2,1': sim('Beacon', '✶', 'TOGGLE_BEACON_LIGHTS', 'lights.beacon'),
    '3,1': sim('Strobes', '✷', 'STROBES_TOGGLE', 'lights.strobe'), '4,1': sim('Nav lights', '◆', 'TOGGLE_NAV_LIGHTS', 'lights.nav'), '5,1': sim('Seatbelts', '⚿', 'CABIN_SEATBELTS_ALERT_SWITCH_TOGGLE', 'seatbelts'),
    '6,1': sim('Main door', '▯', 'TOGGLE_AIRCRAFT_EXIT', 'door_pct', sub='door'), '7,1': sim('Jetway', '⊏', 'TOGGLE_JETWAY'),
    '0,2': sim('GSX menu', '☰', lvar='FSDT_GSX_MENU_OPEN', value=1, state='gsx.menu_open'), '1,2': sim('GSX 1', '1', lvar='FSDT_GSX_MENU_CHOICE', value=0), '2,2': sim('GSX 2', '2', lvar='FSDT_GSX_MENU_CHOICE', value=1),
    '3,2': sim('GSX 3', '3', lvar='FSDT_GSX_MENU_CHOICE', value=2), '4,2': sim('GSX 4', '4', lvar='FSDT_GSX_MENU_CHOICE', value=3), '5,2': sim('GSX 5', '5', lvar='FSDT_GSX_MENU_CHOICE', value=4),
    '6,2': sim('GSX 6', '6', lvar='FSDT_GSX_MENU_CHOICE', value=5), '7,2': sim('GSX 7', '7', lvar='FSDT_GSX_MENU_CHOICE', value=6),
    '0,3': sim('Boarding', '⇡', state='gsx.boarding'), '1,3': sim('Refuel', '⛽', state='gsx.refuel'), '2,3': sim('Catering', '🍽', state='gsx.catering'), '3,3': sim('Pushback', '⇠', state='gsx.departure'),
    '4,3': sim('Deboarding', '⇣', state='gsx.deboarding'), '5,3': sim('AP alt hold', 'ALT', 'AP_ALT_HOLD'), '6,3': sim('AP heading', 'HDG', 'AP_HDG_HOLD'), '7,3': sim('AP nav', 'NAV', 'AP_NAV1_HOLD'),
}, [home_dir])
pages['concorde'][1]['4,2'] = folder('flightdeck', 'Flight deck', 'game')
pages['stream-msfs'][1]['7,2'] = folder('flightdeck', 'Flight deck', 'game')


# ================= v7: Constellation (Terminus telemetry) =================
def cv(sec, path, label, kind='num', unit='', sub='', **kw): return st('const', sec=sec, path=('sections.%s.%s' % (sec, path)) if path else '', label=label, kind=kind, unit=unit, sub=sub, **kw)
def desk(action, label, glyph='✉', seat=''): return st('desk', action=action, label=label, glyph=glyph, seat=seat)
def loc(op, state, label, glyph): return st('local', op2=op, state=state, label=label, glyph=glyph)
SEATS = ['claude-primary', 'claude-ptrboose', 'codex-ptrboose', 'codex-operatore', 'agy-operatore', 'or-review', 't2-cheap', 't0-local']
page('constellation', 'Constellation', {
    '0,0': back(), '1,0': st('peek'), '2,0': cv('terminus', 'door.queued', 'Door queue', path2='sections.terminus.door.running', pre2='running '), '3,0': cv('harmony', 'done_6h', 'Done 6h', path2='sections.harmony.failed_6h', pre2='failed '),
    '4,0': cv('harmony', 'inbox', 'Relay inbox', path2='sections.harmony.inbox_oldest_min', pre2='oldest ', unit2=' min'), '5,0': cv('harmony', 'relay_alive', 'Relay', 'lamp'), '6,0': cv('chord', 'openrouter_usd', 'OR credit', unit='$'), '7,0': home(),
    '0,1': folder('c-harmony', 'Harmony', 'queue'), '1,1': folder('c-terminus', 'Terminus', 'dashboard'), '2,1': folder('c-chord', 'Chord', 'widget'), '3,1': folder('c-mint', 'MINT', 'build'),
    '4,1': folder('c-lumina', 'Lumina', 'palette'), '5,1': folder('c-muse', 'Muse', 'media'), '6,1': folder('c-seats', 'Seats', 'sys'), '7,1': cv('terminus', 'checks.0.state', 'Check', 'lamp', namepath='sections.terminus.checks.0.name'),
    '0,2': cv('chord', 'gpu.util', 'pvf1 GPU', 'pct', path2='sections.chord.gpu.temp_c', unit2=' °C'), '1,2': cv('mint', 'runs.0.progress', 'MINT run', 'num', namepath='sections.mint.runs.0.state'), '2,2': cv('lumina', 'services.0.state', 'Service', 'lamp', namepath='sections.lumina.services.0.name'),
    '3,2': cv('muse', 'pipeline.library', 'Library', path2='sections.muse.pipeline.transcode', pre2='transcode '), '4,2': loc('build', 'builder', 'Builds', '⚒'), '5,2': loc('tdarr', 'tdarr', 'Tdarr', '▶'), '6,2': loc('full', 'full_power', 'Full power', '⚡'), '7,2': loc('overnight', 'overnight', 'Overnight', '☾'),
    '0,3': desk('relay-nudge', 'Nudge relay', '➹'), '1,3': desk('planner-refill', 'Refill planner', '⟳'), '2,3': desk('integrate-round', 'Integrate', '⇉'), '3,3': desk('alert-ack', 'Ack alerts', '✓'),
    '4,3': cv('seats', '', 'Seats'), '5,3': st('phase'), '6,3': status('build'), '7,3': status('state'),
})
hk = {'0,0': back(), '1,0': cv('harmony', 'done_6h', 'Done 6h'), '2,0': cv('harmony', 'failed_6h', 'Failed 6h'), '3,0': cv('harmony', 'inbox', 'Inbox'), '4,0': cv('harmony', 'inbox_oldest_min', 'Oldest', unit=' m'),
      '5,0': cv('harmony', 'planner_yield', 'Planner'), '6,0': cv('harmony', 'relay_alive', 'Relay', 'lamp'), '7,0': home()}
for i in range(8):
    hk['%d,1' % i] = cv('harmony', 'lanes.%d.busy' % i, 'Lane', namepath='sections.harmony.lanes.%d.seat' % i, path2='sections.harmony.lanes.%d.cap' % i, pre2='of ')
for i, sname in enumerate(SEATS):
    hk['%d,2' % i] = desk('seat-pause', 'Pause ' + sname.split('-')[0], '⏸', sname)
    hk['%d,3' % i] = desk('seat-resume', 'Resume ' + sname.split('-')[0], '▶', sname)
page('c-harmony', 'Harmony', hk)
tk = {'0,0': back(), '1,0': cv('terminus', 'door.queued', 'Queued'), '2,0': cv('terminus', 'door.offloadable', 'Offloadable'), '3,0': cv('terminus', 'door.running', 'Running'), '4,0': cv('terminus', 'door.avg_10m', '10m avg'),
      '5,0': cv('terminus', 'door.pressure_on', 'Valve on at'), '6,0': cv('terminus', 'last_deploy.module', 'Last deploy', path2='sections.terminus.last_deploy.at'), '7,0': home()}
for i in range(8): tk['%d,1' % i] = cv('terminus', 'modules.%d.state' % i, 'Module', 'lamp', namepath='sections.terminus.modules.%d.name' % i, path2='sections.terminus.modules.%d.host' % i)
for i in range(8): tk['%d,2' % i] = cv('terminus', 'modules.%d.state' % (i + 8), 'Module', 'lamp', namepath='sections.terminus.modules.%d.name' % (i + 8), path2='sections.terminus.modules.%d.host' % (i + 8))
for i in range(8): tk['%d,3' % i] = cv('terminus', 'checks.%d.state' % i, 'Check', 'lamp', namepath='sections.terminus.checks.%d.name' % i)
page('c-terminus', 'Terminus', tk)
ck = {'0,0': back(), '1,0': cv('chord', 'gpu.util', 'GPU', 'pct'), '2,0': cv('chord', 'gpu.temp_c', 'GPU temp', unit='°'), '3,0': cv('chord', 'gpu.vram_used_gb', 'VRAM', unit='G', path2='sections.chord.gpu.vram_total_gb', pre2='of ', unit2=' G'),
      '4,0': cv('chord', 'openrouter_usd', 'OR credit', unit='$'), '7,0': home()}
for i in range(8): ck['%d,1' % i] = cv('chord', 'tiers.%d.rps' % i, 'Tier', namepath='sections.chord.tiers.%d.name' % i, unit='/s', path2='sections.chord.tiers.%d.p95_ms' % i, pre2='p95 ', unit2=' ms')
for i in range(8): ck['%d,2' % i] = cv('chord', 'models_loaded.%d.vram_gb' % i, 'Model', namepath='sections.chord.models_loaded.%d.name' % i, unit='G')
page('c-chord', 'Chord', ck)
mk3 = {'0,0': back(), '1,0': cv('mint', 'adapters', 'Adapters'), '2,0': cv('mint', 'gpu.util', 'GPU', 'pct'), '3,0': cv('mint', 'gpu.temp_c', 'GPU temp', unit='°'), '7,0': home()}
for i in range(8): mk3['%d,1' % i] = cv('mint', 'runs.%d.progress' % i, 'Run', namepath='sections.mint.runs.%d.id' % i, path2='sections.mint.runs.%d.state' % i)
page('c-mint', 'MINT', mk3)
lk3 = {'0,0': back(), '7,0': home()}
for i in range(24): lk3['%d,%d' % (i % 8, 1 + i // 8)] = cv('lumina', 'services.%d.state' % i, 'Service', 'lamp', namepath='sections.lumina.services.%d.name' % i, path2='sections.lumina.services.%d.ms' % i, unit2=' ms')
page('c-lumina', 'Lumina', lk3)
page('c-muse', 'Muse', {'0,0': back(), '1,0': cv('muse', 'pipeline.intake', 'Intake'), '2,0': cv('muse', 'pipeline.transcode', 'Transcode'), '3,0': cv('muse', 'pipeline.library', 'Library'),
    '4,0': cv('muse', 'pipeline.failed', 'Failed'), '5,0': cv('muse', 'merges_blocked', 'Merges blocked', 'lamp'), '6,0': loc('tdarr', 'tdarr', 'Tdarr node', '▶'), '7,0': home()})
sk2 = {'0,0': back(), '7,0': home()}
for i in range(12): sk2['%d,%d' % (i % 6 + 1 if i < 6 else (i - 6) % 8, 0 if i < 6 else 1)] = st('const', sec='', path='sections.seats.%d.weekly_pct' % i, label='Seat', kind='pct', namepath='sections.seats.%d.seat' % i, path2='sections.seats.%d.reset' % i)
page('c-seats', 'Seats', sk2)
pages['work'][1]['1,0'] = folder('constellation', 'Constellation', 'dashboard')
pages['system'][1]['0,2'] = folder('constellation', 'Constellation', 'dashboard')


# ================= v8: Star Wars Galactic Racer =================
page('racer', 'Galactic Racer', {
    '0,0': back(), '1,0': opener('Galactic Racer', 'steam://rungameid/4078430', 'game'), '2,0': copy_of(HOME, '6,1'), '3,0': copy_of(HOME, '5,2'), '4,0': copy_of(HOME, '5,1'),
    '5,0': mode('game'), '6,0': st('local', op2='fanmax', state='fan_max', label='Fans max', glyph='❄'), '7,0': home(),
    '0,1': scene('racer-action', 'Racer lights'), '1,1': scene('space-voyage', 'Hyperspace'), '2,1': hue('mood', 'all', 'neon', 'Room neon'),
    '3,1': sp('vibe', label='Star Wars', q='Star Wars soundtrack', scene='racer-action', icon='✦', sub='playlist'), '4,1': sp('vibe', label='Race beats', q='synthwave racing', scene='racer-action', icon='⚡', sub='playlist'),
    '5,1': sp('safeplay', label='Safe music', q='StreamBeats synthwave', scene='racer-action'), '6,1': sp('now'), '7,1': sp('next'),
    '0,2': st('status'), '1,2': st('live'), '2,2': st('record'), '3,2': st('replay'), '4,2': scn('Starting Soon'), '5,2': scn('Racer Gameplay', 'Gameplay'), '6,2': scn('Racer Cam Off', 'Cam off'), '7,2': scn('Be Right Back'),
    '0,3': scn('Ending'), '1,3': st('mute', source='Mic/Aux', label='Stream mic'), '2,3': audio('mic'), '3,3': audio('channel', 'Game'), '4,3': audio('channel', 'Chat'), '5,3': audio('mix', step=0.25),
    '6,3': status('water'), '7,3': status('cpu'),
}, [home_dir])
pages['games'][1]['3,0'] = folder('racer', 'Galactic Racer', 'game')
pages['stream'][1]['2,2'] = folder('racer', 'Racer show', 'game') if False else pages['stream'][1]['2,2']


# v8b: ultrawide fit + HDR toggle
pages['racer'][1]['5,3'] = st('fit', mode='fit'); pages['racer'][1]['7,3'] = st('hdr')
pages['stream-setup'][1]['6,3'] = st('fit', mode='fit'); pages['stream-setup'][1]['7,3'] = st('fit', mode='fill'); pages['stream-setup'][1]['5,3'] = st('hdr')
pages['stream-msfs'][1]['7,1'] = st('hdr')


# ================= v9: one-press shows + Twitch titles =================
def show(id, label=None): return st('show', show=id, **({'label': label} if label else {}))
def title(k): return st('title', key=k)
pages['racer'][1]['6,0'] = show('racer', 'Race night'); pages['racer'][1]['6,3'] = title('racer')
pages['racer'][1]['5,3'] = show('_return')
pages['concorde'][1]['7,2'] = show('concorde', 'Concorde show'); pages['concorde'][1]['6,3'] = title('concorde')
pages['stream-factorio'][1]['5,0'] = show('factorio', 'Factory night'); pages['stream-factorio'][1]['6,0'] = title('factorio')
pages['stream-rimworld'][1]['5,0'] = show('rimworld', 'Colony night'); pages['stream-rimworld'][1]['6,0'] = title('rimworld')
pages['stream-msfs'][1]['5,0'] = title('msfs')
page('shows', 'Shows', {
    '0,0': back(), '1,0': show('racer', 'Race night'), '2,0': show('concorde', 'Concorde show'), '3,0': show('factorio', 'Factory night'), '4,0': show('rimworld', 'Colony night'), '5,0': st('twitchlink'), '6,0': show('_return'), '7,0': home(),
    '0,1': title('racer'), '1,1': title('concorde'), '2,1': title('factorio'), '3,1': title('rimworld'), '4,1': title('chatting'), '5,1': st('status'), '6,1': st('live'), '7,1': st('hdr'),
})
pages['stream'][1]['0,2'] = folder('shows', 'Shows', 'play')
pages['games'][1]['4,0'] = folder('shows', 'Shows', 'play')

# ---------------- write ----------------
root = os.path.join(OUT, PROFILE + '.sdProfile')
if os.path.exists(root):   # previous build -> archive (no deletes on the PC)
    import time; arc = os.path.join(os.path.dirname(OUT.rstrip('/')) or '.', '..', 'archive', 'profile-src-' + time.strftime('%m%d-%H%M%S'))
    os.makedirs(arc, exist_ok=True); shutil.move(root, os.path.join(arc, os.path.basename(root)))
os.makedirs(os.path.join(root, 'Profiles'))
home_id = pid('home')
json.dump({"Device": DEVICE, "Name": "Home", "Pages": {"Current": home_id.lower(), "Default": home_id.lower(), "Pages": [home_id.lower()]}, "Version": "3.0"},
          open(os.path.join(root, 'manifest.json'), 'w'), indent=1)
for name, (title, keys, imgs) in pages.items():
    d = os.path.join(root, 'Profiles', pid(name)); os.makedirs(d)
    for src in imgs:
        si = os.path.join(src, 'Images')
        if os.path.isdir(si):
            for f in os.listdir(si):
                os.makedirs(os.path.join(d, 'Images'), exist_ok=True); shutil.copy2(os.path.join(si, f), os.path.join(d, 'Images', f))
    json.dump({"Controllers": [{"Actions": keys, "Type": "Keypad"}], "Icon": "", "Name": title}, open(os.path.join(d, 'manifest.json'), 'w'), indent=1)
print('pages', len(pages), 'keys', sum(len(k) for _, k, _ in pages.values()), 'playlists', len(pl), '->', root)
