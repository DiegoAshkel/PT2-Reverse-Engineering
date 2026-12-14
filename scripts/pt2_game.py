"""Localiza a pasta do jogo PT2 (a que contem Data/ e Bin/) para os scripts que leem 'Data/...' relativo ao cwd.

Ordem: argumento --game <pasta> -> env PT2_GAME_DIR -> env PT2_DATA (pasta Data) -> %APPDATA%/PT2ReverseEngineering/settings.json
       (gravado pelos viewers .NET) -> registro do Windows -> cwd (se tiver Data/).
Uso: `import pt2_game; pt2_game.use_game_dir()` no topo do script (faz chdir para a pasta do jogo)."""
import os, sys, json


def _saved():
    try:
        with open(os.path.join(os.environ.get('APPDATA', ''), 'PT2ReverseEngineering', 'settings.json'), encoding='utf-8') as f:
            return json.load(f).get('GameDir')
    except Exception:
        return None


def _registry():
    try:
        import winreg
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, r'SOFTWARE\WOW6432Node\Yedang Online\PristonTale2') as k:
            return winreg.QueryValueEx(k, 'Directory')[0]
    except Exception:
        return None


def game_dir():
    cand = []
    if '--game' in sys.argv:
        i = sys.argv.index('--game')
        if i + 1 < len(sys.argv):
            cand.append(sys.argv[i + 1])
            del sys.argv[i:i + 2]
    cand += [os.environ.get('PT2_GAME_DIR'), os.path.dirname(os.environ['PT2_DATA'].rstrip('\\/')) if os.environ.get('PT2_DATA') else None,
             _saved(), _registry(), os.getcwd()]
    for c in cand:
        if c and os.path.isdir(os.path.join(c, 'Data')):
            return os.path.abspath(c)
    return None


def use_game_dir():
    g = game_dir()
    if g is None:
        sys.exit('Pasta do jogo PT2 nao encontrada. Use --game <pasta>, defina PT2_GAME_DIR, ou rode a partir da pasta do jogo.')
    os.chdir(g)
    return g
