# Embedded in the Windows application. Only the JSON request is read from stdin.
import contextlib
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
import urllib.parse

CONFIG = Path.home() / '.openclaw' / 'openclaw.json'
ARCHIVE = Path.home() / '.local' / 'state' / 'claw-bridge'
CLI = ''


class Problem(Exception):
    pass


def require(value, reason='bad_data'):
    if not value:
        raise Problem(reason)


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def literal(key):
    return (isinstance(key, str) and key.strip() == key and bool(key)
            and not key.startswith(('$', 'env:', 'file:', 'secret:', 'store:'))
            and not any(x in key for x in ('***', '••', '__REDACTED__', '\r', '\n', '\x00')))


def public_url(value):
    try:
        u = urllib.parse.urlsplit(value)
        if (u.scheme in ('http', 'https') and u.hostname and not u.username
                and not u.password and not u.query and not u.fragment and '@' not in u.netloc):
            return value
    except (ValueError, TypeError):
        pass
    return ''


def guard_json(pairs):
    obj = dict(pairs)
    require(len(obj) == len(pairs) and '$include' not in obj, 'invalid_json')
    return obj


def parse(raw):
    try:
        cfg = json.loads(raw.decode('utf-8-sig'), object_pairs_hook=guard_json,
                         parse_constant=lambda s: require(False, 'invalid_json'))
    except (ValueError, UnicodeError):
        raise Problem('invalid_json') from None
    require(isinstance(cfg, dict) and '$include' not in cfg, 'invalid_json')
    require(isinstance(cfg.get('models', {}), dict)
            and isinstance(cfg.get('models', {}).get('providers', {}), dict), 'invalid_json')
    return cfg


def catalog(cfg):
    return cfg.get('models', {}).get('providers', {})


def default_model(cfg):
    model = cfg.get('agents', {}).get('defaults', {}).get('model', '')
    if isinstance(model, dict):
        model = model.get('primary', '')
    return str(model).split('@')[0]


def last_backup(rev):
    if not ARCHIVE.is_dir() or ARCHIVE.is_symlink():
        return None
    matches = sorted(ARCHIVE.glob('import-*-' + rev + '.json'), reverse=True)
    for path in matches:
        if path.is_file() and not path.is_symlink() and path.name.count('-') == 3:
            original = path.name.split('-')[2]
            if digest(path.read_bytes()) == original:
                return path
    return None


def summary(cfg, rev, salt):
    require(re.fullmatch('[0-9a-f]{32}', salt))
    rows = []
    profiles = cfg.get('auth', {}).get('profiles', {})
    for ident, p in catalog(cfg).items():
        key = p.get('apiKey')
        models = [{'id': x['id'], 'name': x.get('name') or x['id']}
                  for x in p.get('models', []) if isinstance(x, dict) and x.get('id')]
        rows.append(dict(id=ident, name=p.get('name', ''), baseUrl=public_url(p.get('baseUrl', '')), api=p.get('api', ''),
                         models=models, hasKey=bool(key),
                         tag=digest((salt + key).encode()) if literal(key) else '',
                         profile=any(x.startswith(ident + ':') for x in profiles),
                         extraHeaders=bool(set(p.get('headers') or {}) - {'User-Agent'}),
                         ua=(p.get('headers') or {}).get('User-Agent', '')))
    last = last_backup(rev)
    return dict(revision=rev, rows=rows, defaultModel=default_model(cfg),
                reserved=sorted({x.split(':')[0] for x in profiles}),
                undo=last.name if last else '', config=str(CONFIG), archive=str(ARCHIVE))


def clean_provider(source):
    url = public_url(source.get('baseUrl', ''))
    require(url and not any(c.isspace() for c in url) and chr(92) not in url, 'bad_url')
    parts = urllib.parse.urlsplit(url)
    require(parts.scheme == 'https' or parts.hostname in ('127.0.0.1', 'localhost', '::1'), 'bad_url')
    require(literal(source.get('apiKey')), 'bad_key')
    require(isinstance(source.get('api'), str) and source['api'], 'bad_provider')
    result = {k: source[k] for k in ('baseUrl', 'api', 'apiKey')}
    headers = source.get('headers') or {}
    require(isinstance(headers, dict) and not (set(headers) - {'User-Agent'}), 'unsupported')
    if headers:
        ua = headers['User-Agent']
        require(isinstance(ua, str) and '\n' not in ua and '\r' not in ua)
        result['headers'] = {'User-Agent': ua}
    models = {}
    for model in source['models']:
        mid = model.get('id')
        require(isinstance(mid, str) and mid.strip() == mid and mid and '\n' not in mid
                and '\r' not in mid and '\x00' not in mid and mid not in models, 'bad_model')
        fields = ('id', 'name', 'input', 'cost', 'reasoning', 'contextWindow', 'maxTokens')
        item = {k: model[k] for k in fields if model.get(k) is not None}
        item['name'] = item.get('name') or mid
        models[mid] = item
    require(models, 'bad_model')
    result['models'] = list(models.values())
    return result


def merge(cfg, req):
    name = req['target']
    require(re.fullmatch('[a-z0-9][a-z0-9_-]{0,100}', name), 'bad_provider')
    providers = cfg.setdefault('models', {}).setdefault('providers', {})
    incoming = clean_provider(req['source'])
    if name not in providers:
        require(req['create'] and name.startswith('ccswitch-'), 'conflict')
        require(not any(x.startswith(name + ':') for x in cfg.get('auth', {}).get('profiles', {})), 'conflict')
        providers[name] = incoming
        return dict(count=len(incoming['models']), target=name, created=True,
                    models=incoming['models'])
    old = providers[name]
    require(not req['create'] and old['baseUrl'].rstrip('/') == incoming['baseUrl'].rstrip('/')
            and old.get('api') == incoming['api'] and old.get('apiKey') == incoming['apiKey']
            and (old.get('headers') or {}) == (incoming.get('headers') or {}), 'conflict')
    known = {m['id'] for m in old.get('models', [])}
    extra = [m for m in incoming['models'] if m['id'] not in known]
    old.setdefault('models', []).extend(extra)
    return dict(count=len(extra), target=name, created=False, models=extra)


def expand_linux(value, home):
    require(isinstance(value, str) and value and not any(ord(c)<32 for c in value), 'path')
    if value.startswith('~/'):
        value = str(home / value[2:])
    path = Path(value)
    require(path.is_absolute() and '..' not in path.parts and not value.startswith('//'), 'path')
    return path


def archive_for(home, config):
    folder = home / '.local' / 'state' / 'claw-bridge'
    if config == home / '.openclaw' / 'openclaw.json':
        return folder
    return folder / digest(str(config).encode())[:24]


def config_candidates(home, env):
    paths = []
    for value in (env.get('OPENCLAW_CONFIG_PATH'), env.get('OPENCLAW_STATE_DIR', '').rstrip('/') + '/openclaw.json' if env.get('OPENCLAW_STATE_DIR') else None):
        if value:
            try:
                paths.append(expand_linux(value, home))
            except Problem:
                pass
    paths.append(home / '.openclaw' / 'openclaw.json')
    paths.extend(sorted(home.glob('.openclaw-*/openclaw.json')))
    paths.append(home / '.config' / 'openclaw' / 'openclaw.json')
    return [str(p) for p in dict.fromkeys(paths) if p.is_file() and not p.is_symlink() and not p.parent.is_symlink()]


def cli_candidates(home):
    dirs = [Path('/usr/local/bin'), Path('/usr/bin'), home/'.local/bin', home/'.npm-global/bin',
            home/'.npm/bin', home/'.local/share/pnpm', home/'.bun/bin', home/'.volta/bin',
            home/'.openclaw/bin', home/'.local/share/mise/shims', Path('/opt/openclaw/bin'),
            Path('/snap/bin'), Path('/bin')]
    dirs += sorted(home.glob('.nvm/versions/node/*/bin'), reverse=True)
    dirs += sorted(home.glob('.local/share/fnm/node-versions/*/installation/bin'), reverse=True)
    dirs += [Path(p) for p in os.environ.get('PATH','').split(':')
             if p.startswith('/') and not p.startswith('/mnt/')]
    seen = set()
    for directory in dirs:
        path = directory/'openclaw'
        if path.is_file() and os.access(path,os.X_OK) and path.resolve() not in seen:
            seen.add(path.resolve())
            yield str(path)


def detect(target):
    import pwd
    require(sys.version_info >= (3,8), 'python')
    me = pwd.getpwuid(os.getuid())
    home = Path(me.pw_dir)
    require(not target.get('user') or me.pw_name == target['user'], 'user')
    accounts = [me.pw_name]
    for p in pwd.getpwall():
        if (p.pw_uid == 0 or 1000 <= p.pw_uid < 65534 or p.pw_dir.startswith('/home/') or p.pw_name == 'openclaw') and p.pw_name not in accounts:
            accounts.append(p.pw_name)
    return dict(user=me.pw_name, home=str(home), users=accounts,
                configs=config_candidates(home, os.environ), clis=list(cli_candidates(home)),
                python='.'.join(map(str,sys.version_info[:3])))


def setup(target):
    global CONFIG, CLI, ARCHIVE
    import pwd
    me = pwd.getpwuid(os.getuid())
    require(target.get('user') == me.pw_name, 'user')
    home = Path(me.pw_dir)
    config = expand_linux(target.get('config'),home)
    require(config.suffix == '.json' and not config.parent.is_symlink(), 'path')
    CONFIG = config
    CLI = ''
    if target.get('cli'):
        cli = expand_linux(target.get('cli'),home)
        require(cli.name == 'openclaw', 'cli_path')
        if cli.is_file() and os.access(cli, os.X_OK):
            CLI = str(cli)
    ARCHIVE = archive_for(home, CONFIG)


def write_block():
    if not CLI:
        return '未找到可执行的 openclaw。可查看配置，请先在「环境设置」指定 CLI 路径。'
    for path in (CONFIG,CONFIG.parent):
        info=path.stat()
        if info.st_uid != os.getuid() or info.st_mode & 0o022 or not os.access(path,os.W_OK):
            return '配置或上级目录的属主、写入权限不符合要求，当前仅可查看。'
    return ''


def dispatch(envelope):
    require(sys.version_info >= (3,8), 'python')
    target, req = envelope['target'], envelope['request']
    if req['op']=='detect':
        return detect(target)
    setup(target)
    return run(req)


def validate(file):
    require(CLI, 'cli_path')
    env = dict(os.environ, OPENCLAW_CONFIG_PATH=str(file), NO_COLOR='1')
    env['PATH'] = str(Path(CLI).parent) + os.pathsep + env.get('PATH','/usr/local/bin:/usr/bin:/bin')
    try:
        proc = subprocess.run([CLI, 'config', 'validate'], timeout=22, env=env,
                              stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    except (OSError, subprocess.TimeoutExpired):
        raise Problem('cli') from None
    require(proc.returncode == 0, 'invalid')


@contextlib.contextmanager
def staged(raw):
    fd, filename = tempfile.mkstemp(dir=CONFIG.parent, prefix='.claw-bridge-', suffix='.json')
    candidate = Path(filename)
    try:
        with os.fdopen(fd, 'wb') as f:
            f.write(raw)
            f.flush()
            os.fsync(f.fileno())
        yield candidate
    finally:
        candidate.unlink(missing_ok=True)


def write_checked(before, after, action):
    require(before != after, 'same')
    with staged(after) as candidate:
        validate(candidate)
        require(candidate.read_bytes() == after, 'invalid')
        require(CONFIG.read_bytes() == before, 'changed')
        now = time.time_ns()
        filename = '%s-%d-%s-%s.json' % (action, now, digest(before), digest(after))
        backup = ARCHIVE / filename
        with os.fdopen(os.open(backup, os.O_EXCL | os.O_CREAT | os.O_WRONLY, 0o600), 'wb') as f:
            f.write(before)
            f.flush()
            os.fsync(f.fileno())
        require(backup.read_bytes() == before, 'backup')
        require(CONFIG.read_bytes() == before and not CONFIG.is_symlink(), 'changed')
        os.replace(candidate, CONFIG)
        try:
            validate(CONFIG)
        except Problem:
            require(CONFIG.read_bytes() == after, 'check_manually')
            with staged(before) as previous:
                os.replace(previous, CONFIG)
            raise Problem('rolled_back') from None
        require(CONFIG.read_bytes() == after, 'check_manually')
        return filename


def set_default_value(cfg, model):
    require(isinstance(model, str) and re.fullmatch(r'[a-z0-9][a-z0-9_-]{0,100}/[^/\s]+', model), 'default_model')
    provider, model_id = model.split('/', 1)
    require(any(isinstance(x, dict) and x.get('id') == model_id for x in catalog(cfg).get(provider, {}).get('models', [])), 'default_model')
    agents = cfg.setdefault('agents', {})
    defaults = agents.setdefault('defaults', {})
    old = defaults.get('model')
    previous = default_model(cfg)
    if isinstance(old, dict):
        old['primary'] = model
    else:
        defaults['model'] = {'primary': model}
    return previous


def provider_models(value, old=None):
    require(isinstance(value, list) and value, 'provider_invalid')
    old_by_id = {m.get('id'): m for m in (old or [])
                 if isinstance(m, dict) and isinstance(m.get('id'), str)}
    result = []
    seen = set()
    for item in value:
        mid = item.get('id') if isinstance(item, dict) else item
        require(isinstance(mid, str) and mid.strip() == mid and mid and
                '\n' not in mid and '\r' not in mid and '\x00' not in mid and mid not in seen,
                'provider_invalid')
        seen.add(mid)
        previous = old_by_id.get(mid)
        result.append(dict(previous) if previous else {'id': mid, 'name': mid})
    return result


def save_provider_value(cfg, request):
    draft = request.get('provider') or {}
    require(isinstance(draft, dict), 'provider_invalid')
    ident = draft.get('id', '')
    require(isinstance(ident, str) and re.fullmatch(r'[a-z0-9][a-z0-9_-]{0,100}', ident), 'provider_invalid')
    providers = cfg.setdefault('models', {}).setdefault('providers', {})
    create = bool(request.get('create'))
    old = providers.get(ident)
    if create:
        require(old is None, 'provider_exists')
        old = None
    else:
        require(isinstance(old, dict), 'provider_missing')
    url = public_url(draft.get('baseUrl', ''))
    require(url and not any(c.isspace() for c in url) and '\\' not in url, 'provider_invalid')
    parts = urllib.parse.urlsplit(url)
    require(parts.scheme == 'https' or parts.hostname in ('127.0.0.1', 'localhost', '::1'), 'provider_invalid')
    api = draft.get('api', '')
    require(isinstance(api, str) and api.strip() == api and api, 'provider_invalid')
    keep = bool(draft.get('keepKey'))
    key = old.get('apiKey') if keep and old is not None else draft.get('apiKey', '')
    if keep and old is not None:
        require(isinstance(key, str) and key, 'provider_invalid')
    else:
        require(literal(key), 'provider_invalid')
    headers = {}
    ua = draft.get('ua', '')
    require(isinstance(ua, str) and '\n' not in ua and '\r' not in ua, 'provider_invalid')
    if ua:
        headers['User-Agent'] = ua
    models = provider_models(draft.get('models'), old.get('models', []) if old else None)
    updated = {'baseUrl': url, 'api': api, 'apiKey': key, 'models': models}
    display_name = draft.get('name', '')
    require(isinstance(display_name, str) and '\n' not in display_name and '\r' not in display_name, 'provider_invalid')
    if display_name:
        updated['name'] = display_name
    if headers:
        updated['headers'] = headers
    if old and set(old.get('headers') or {}) - {'User-Agent'}:
        require(False, 'unsupported')
    providers[ident] = updated
    return dict(id=ident, created=create, count=len(models))


def delete_provider_value(cfg, target):
    require(isinstance(target, str) and target, 'provider_missing')
    providers = catalog(cfg)
    require(target in providers, 'provider_missing')
    current = default_model(cfg)
    require(not current.startswith(target + '/'), 'provider_default')
    del providers[target]
    return target


def handle(req):
    op = req['op']
    require(CONFIG.is_file() and not CONFIG.is_symlink(), 'missing')
    raw = CONFIG.read_bytes()
    cfg = parse(raw)
    rev = digest(raw)
    require(CONFIG.name == 'openclaw.json' or any(k in cfg for k in ('models','agents','gateway','wizard','channels')), 'not_claw')
    if op == 'list':
        return summary(cfg, rev, req['salt'])
    require(req['revision'] == rev, 'changed')
    if op == 'show':
        key = catalog(cfg)[req['target']].get('apiKey')
        require(literal(key), 'bad_key')
        return dict(key=key)
    if op == 'undo':
        backup = last_backup(rev)
        require(backup and backup.name == req['undo'], 'changed')
        restored = backup.read_bytes()
        require(digest(restored) == backup.name.split('-')[2], 'backup')
        parse(restored)
        return dict(backup=write_checked(raw, restored, 'restore'))
    if op == 'set_default':
        model = req.get('model', '')
        previous = default_model(cfg)
        require(previous != model, 'same')
        set_default_value(cfg, model)
        new = (json.dumps(cfg, ensure_ascii=False, indent=2, allow_nan=False) + '\n').encode()
        return dict(model=model, previous=previous,
                    backup=write_checked(raw, new, 'default'))
    if op == 'save_provider':
        detail = save_provider_value(cfg, req)
        new = (json.dumps(cfg, ensure_ascii=False, indent=2, allow_nan=False) + '\n').encode()
        return dict(detail=detail, backup=write_checked(raw, new, 'provider'))
    if op == 'delete_provider':
        target = delete_provider_value(cfg, req.get('target', ''))
        new = (json.dumps(cfg, ensure_ascii=False, indent=2, allow_nan=False) + '\n').encode()
        return dict(target=target, backup=write_checked(raw, new, 'delete'))
    require(op == 'add')
    detail = merge(cfg, req)
    if detail['count'] == 0:
        return dict(count=0, backup='')
    new = (json.dumps(cfg, ensure_ascii=False, indent=2, allow_nan=False) + '\n').encode()
    return dict(count=detail['count'], backup=write_checked(raw, new, 'import'))


def run(req):
    import fcntl
    os.umask(0o077)
    if req['op'] in ('add', 'undo', 'set_default', 'save_provider', 'delete_provider'):
        require(CLI, 'cli_path')
        require(CONFIG.is_file() and not CONFIG.is_symlink() and not CONFIG.parent.is_symlink(), 'missing')
        for path in (CONFIG, CONFIG.parent):
            info = path.stat()
            require(info.st_uid == os.getuid() and not info.st_mode & 0o022, 'permission')
        require(not ARCHIVE.parent.is_symlink(), 'backup')
        ARCHIVE.mkdir(parents=True, exist_ok=True, mode=0o700)
        require(not ARCHIVE.is_symlink() and ARCHIVE.stat().st_uid == os.getuid(), 'backup')
        ARCHIVE.chmod(0o700)
        fd=os.open(ARCHIVE / 'write.lock', os.O_CREAT | os.O_WRONLY | os.O_NOFOLLOW, 0o600)
        with os.fdopen(fd, 'a') as lock:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            return handle(req)
    result = handle(req)
    if req['op']=='list':
        result['blocked']=write_block()
    return result


if __name__ == '__main__':
    try:
        answer = dispatch(json.load(sys.stdin.buffer))
    except Problem as e:
        answer = dict(error=str(e))
    except PermissionError:
        answer = dict(error='permission')
    except BlockingIOError:
        answer = dict(error='busy')
    except Exception:
        answer = dict(error='failed')
    print(json.dumps(answer, ensure_ascii=True))
