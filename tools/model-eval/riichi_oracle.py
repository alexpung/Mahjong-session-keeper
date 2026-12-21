# Cross-checks the riichi verdicts of the real hands with the Python `mahjong` scorer (ron, seat South, round East, no riichi).
import json, sys
from mahjong.hand_calculating.hand import HandCalculator
from mahjong.hand_calculating.hand_config import HandConfig, OptionalRules
from mahjong.meld import Meld
from mahjong.constants import EAST, SOUTH
calc = HandCalculator()
opts = OptionalRules(has_open_tanyao=True, has_aka_dora=False, has_double_yakuman=False, kiriage=False)

def idx(t):  # "5m" -> 34-index
    n, s = int(t[0]), t[1]
    return {'m': 0, 'p': 9, 's': 18, 'z': 27}[s] + n - 1

def parse(h):
    out, d = [], ''
    for c in h:
        if c.isdigit(): d += c
        else: out += [idx(x + c) for x in d]; d = ''
    return out

def judge(hand, melds):
    used = [0] * 34; tiles136 = []; pm = []
    def take(i):
        t = i * 4 + used[i]; used[i] += 1; return t
    for m in melds:
        kind, first = m.split(' ')[:2]; f = idx(first); concealed = m.endswith('concealed')
        ids = [f, f + 1, f + 2] if kind == 'chow' else [f] * (3 if kind == 'pung' else 4)
        ts = [take(i) for i in ids]; tiles136 += ts
        pm.append(Meld(meld_type={'chow': Meld.CHI, 'pung': Meld.PON, 'kong': Meld.KAN}[kind], tiles=ts, opened=not concealed))
    conc = [take(i) for i in parse(hand)]; tiles136 += conc
    n = len(parse(hand)) + 3 * len(melds)
    if n == 13:
        total, waits = 0, []
        for t in range(34):
            if parse(hand).count(t) + sum(1 for m in melds for x in [0] if False) >= 4: pass
            name = f"{t % 9 + 1 if t < 27 else t - 26}{'mpsz'[t // 9]}"
            if sum(1 for x in parse(hand) if x == t) + sum((3 if m.startswith('pung') else 4) if idx(m.split(' ')[1]) == t else (1 if m.startswith('chow') and 0 <= t - idx(m.split(' ')[1]) <= 2 else 0) for m in melds) >= 4: continue
            v = judge(hand + name, melds)
            if v[0] in ('win', 'win by tsumo only', 'no yaku'): waits.append(name); total += v[1]
        return ('ready', total, ' '.join(waits)) if waits else ('not ready', 0, '')
    if n != 14: return ('wrong count', 0, '')
    best = None
    for tsumo in (False, True):
        for w in sorted(set(t // 4 for t in conc)):
            wt = [t for t in conc if t // 4 == w][0]
            r = calc.estimate_hand_value(tiles136, wt, melds=pm or None,
                config=HandConfig(is_tsumo=tsumo, player_wind=SOUTH, round_wind=EAST, options=opts))
            if r.error == 'hand_not_winning': continue
            if r.error: v = ('no yaku', 0, '')
            else:
                base = min(2000, r.fu * 2 ** (r.han + 2)) if r.han < 5 else {5: 2000, 6: 3000, 7: 3000, 8: 4000, 9: 4000, 10: 4000}.get(r.han, 6000 if r.han < 13 else 8000)
                if r.han >= 13: base = 8000 if r.han < 26 else 8000 * (r.han // 13)
                v = ('win by tsumo only' if tsumo else 'win', base, f'{r.han} han {r.fu} fu {[str(y) for y in r.yaku]}')
            rank = {'win': 3, 'win by tsumo only': 2, 'no yaku': 1}[v[0]]
            if best is None or (rank, v[1]) > best[0]: best = ((rank, v[1]), v)
        if best and best[1][0] == 'win': break
    return best[1] if best else ('not complete', 0, '')

ok = bad = 0
for v in json.load(open(sys.argv[1])):
    o = judge(v['hand'], list(v['melds']))
    app = (v['truth']['Kind'], v['truth']['Points'])
    if (o[0], o[1]) == app: ok += 1
    else: bad += 1; print('DIFF', v['photo'], v['hand'], v['melds'], 'app', v['truth'], 'oracle', o)
print(f'oracle agrees on {ok}/{ok + bad} real hands')
