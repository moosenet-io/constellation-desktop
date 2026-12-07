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
