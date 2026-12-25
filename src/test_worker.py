"""Offline tests using only temporary configuration files and fictional keys."""
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import worker as w


class Tests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        self.path = root / "openclaw.json"
        self.old = b'{"agents":{"defaults":{"model":"abc/a@default"}},"other":[2,3]}'
        self.path.write_bytes(self.old)
        for key, value in [('CONFIG',self.path),('ARCHIVE',root),('validate',lambda p: w.parse(p.read_bytes()))]:
            p = patch.object(w, key, value)
            p.start()
            self.addCleanup(p.stop)
        self.req = dict(op='add', target='ccswitch-abc', create=True, revision=w.digest(self.old),
                        source=dict(baseUrl='https://example.org/v1', api='openai-completions',
                                    apiKey='test-value', models=[{'id':'m1','input':['text']}],
                                    headers={'User-Agent':'test'}))

    def snapshot(self):
        return w.handle(dict(op='list', salt='a'*32))

    def add(self):
        return w.handle(self.req)

    def test_restore(self):
        self.assertEqual(1,self.add()['count'])
        state = self.snapshot()
        self.assertTrue(state['undo'])
        self.assertEqual(state['defaultModel'],'abc/a')
        self.assertNotIn('test-value',str(state))
        self.assertEqual(w.parse(self.path.read_bytes())['other'], [2,3])
        w.handle(dict(op='undo', revision=state['revision'],undo=state['undo']))
        self.assertEqual(self.path.read_bytes(),self.old)

    def test_conflict(self):
        self.add()
        self.req.update(revision=self.snapshot()['revision'],create=False)
        self.assertEqual(self.add()['count'],0)
        self.req['source']['models'].append({'id':'m2'})
        self.assertEqual(self.add()['count'],1)
        self.req.update(revision=self.snapshot()['revision'])
        self.req['source']['apiKey']='different'
        with self.assertRaisesRegex(w.Problem,'conflict'): self.add()

    def test_concurrent(self):
        self.path.write_bytes(self.old+b' ')
        with self.assertRaisesRegex(w.Problem,'changed'): self.add()
        self.assertEqual(self.path.read_bytes(), self.old+b' ')

    def test_reject_invalid(self):
        with patch.object(w,'validate',side_effect=w.Problem("invalid")):
            with self.assertRaisesRegex(w.Problem,'invalid'): self.add()
        self.assertEqual(self.path.read_bytes(),self.old)

    def test_rollback(self):
        with patch.object(w,'validate',side_effect=[None,w.Problem('invalid')]):
            with self.assertRaisesRegex(w.Problem,'rolled_back'): self.add()
        self.assertEqual(self.path.read_bytes(),self.old)

    def test_guard(self):
        self.req['source']['baseUrl']='http://example.org'
        with self.assertRaisesRegex(w.Problem,'bad_url'): self.add()
        self.req['source']['baseUrl']='https://example.org'
        self.req['source']['apiKey']='$SECRET'
        with self.assertRaisesRegex(w.Problem,'bad_key'): self.add()
        with self.assertRaisesRegex(w.Problem,'invalid_json'): w.parse(b'{"a":0,"a":1}')

    def test_matching_win_provider(self):
        self.req['target']='ccswitch-abc-win'
        self.assertEqual(1,self.add()['count'])
        before=self.path.read_bytes()
        state=self.snapshot()
        self.req.update(revision=state['revision'],create=False)
        self.assertEqual(0,self.add()['count'])
        self.assertEqual(before,self.path.read_bytes())
        self.assertEqual(state['undo'],self.snapshot()['undo'])
        self.assertEqual(w.parse(before)['agents']['defaults']['model'],'abc/a@default')

    def test_view_wsl_without_windows_entry(self):
        self.add()
        state=self.snapshot()
        show=dict(op='show',target=self.req['target'],revision=state['revision'])
        self.assertEqual(w.handle(show)['key'],self.req['source']['apiKey'])
        self.path.write_bytes(self.path.read_bytes()+b' ')
        with self.assertRaisesRegex(w.Problem,'changed'): w.handle(show)

    def test_header_and_api_conflict(self):
        self.add()
        before=self.path.read_bytes()
        self.req.update(revision=self.snapshot()['revision'],create=False)
        self.req['source']['headers']['User-Agent']='different'
        with self.assertRaisesRegex(w.Problem,'conflict'): self.add()
        self.req['source']['headers']={'User-Agent':'test'}
        self.req['source']['api']='another-api'
        with self.assertRaisesRegex(w.Problem,'conflict'): self.add()
        self.assertEqual(before,self.path.read_bytes())

    def test_corrupt_backup(self):
        self.add()
        state=self.snapshot()
        (w.ARCHIVE/state['undo']).write_bytes(b'changed')
        self.assertFalse(self.snapshot()['undo'])
        with self.assertRaisesRegex(w.Problem,'changed'):
            w.handle(dict(op='undo', revision=state['revision'],undo=state['undo']))

    def test_profile_collision(self):
        cfg={'auth':{'profiles':{'ccswitch-abc:main':{}}}}
        with self.assertRaisesRegex(w.Problem,'conflict'): w.merge(cfg,self.req)

    def test_profile_discovery(self):
        root=self.path.parent
        paths=[root/'.openclaw'/'openclaw.json', root/'.openclaw-work'/'openclaw.json',
               root/'.config'/'openclaw'/'openclaw.json']
        for path in paths:
            path.parent.mkdir(parents=True)
            path.write_bytes(self.old)
        self.assertEqual(w.config_candidates(root,{}),[str(p) for p in paths])

    def test_empty_home(self):
        self.assertEqual(w.config_candidates(self.path.parent,{}),[])

    def test_backup_isolation(self):
        root=self.path.parent
        a=root/'.openclaw'/'openclaw.json'
        b=root/'.openclaw-work'/'openclaw.json'
        c=root/'Second User'/'openclaw.json'
        self.assertEqual(w.archive_for(root,a),root/'.local'/'state'/'claw-bridge')
        self.assertEqual(len({w.archive_for(root,p) for p in [a,b,c]}),3)

    def test_invalid_config_path(self):
        for value in ('/home/a/../b.json','file.json','//server/share/file.json','/tmp/file\\n.json'):
            with self.assertRaisesRegex(w.Problem,'path'):
                w.expand_linux(value,self.path.parent)

    def test_missing_cli(self):
        with patch.object(w,'CLI',''):
            self.assertTrue(w.write_block())

    def test_no_stale_restore(self):
        self.add()
        s=self.snapshot()
        self.path.write_bytes(self.path.read_bytes()+b' ')
        self.assertFalse(self.snapshot()['undo'])
        with self.assertRaisesRegex(w.Problem,'changed'):
            w.handle(dict(op='undo', revision=s['revision'],undo=s['undo']))

    def provider_request(self, create=False, ident='edited'):
        state = self.snapshot()
        return dict(op='save_provider', revision=state['revision'], create=create,
                    provider=dict(id=ident, baseUrl='https://edited.example/v1', api='openai-responses',
                                  apiKey='new-value', keepKey=False, ua='bridge-test',
                                  models=['m1', 'm2']))

    def test_edit_provider_and_keep_key(self):
        self.add()
        request = self.provider_request()
        request['provider']['id'] = 'ccswitch-abc'
        request['provider']['keepKey'] = True
        request['provider']['apiKey'] = None
        result = w.handle(request)
        self.assertEqual(result['detail']['id'], 'ccswitch-abc')
        cfg = w.parse(self.path.read_bytes())
        provider = cfg['models']['providers']['ccswitch-abc']
        self.assertEqual(provider['apiKey'], 'test-value')
        self.assertEqual(provider['baseUrl'], 'https://edited.example/v1')
        self.assertEqual([m['id'] for m in provider['models']], ['m1', 'm2'])

    def test_create_duplicate_and_delete_default_guard(self):
        result = w.handle(self.provider_request(create=True))
        self.assertTrue(result['detail']['created'])
        with self.assertRaisesRegex(w.Problem, 'provider_exists'):
            w.handle(self.provider_request(create=True))
        state = self.snapshot()
        cfg = w.parse(self.path.read_bytes())
        cfg['agents']['defaults']['model'] = 'edited/m1'
        self.path.write_bytes((__import__('json').dumps(cfg) + '\n').encode())
        state = self.snapshot()
        with self.assertRaisesRegex(w.Problem, 'provider_default'):
            w.handle(dict(op='delete_provider', revision=state['revision'], target='edited'))
        cfg['agents']['defaults']['model'] = ''
        self.path.write_bytes((__import__('json').dumps(cfg) + '\n').encode())
        state = self.snapshot()
        w.handle(dict(op='delete_provider', revision=state['revision'], target='edited'))
        self.assertNotIn('edited', w.parse(self.path.read_bytes())['models']['providers'])


if __name__ == '__main__':
    unittest.main()
