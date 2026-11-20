import base64
import os
import pytest
from fastapi.testclient import TestClient
from instant_backend.app import AnalysisInput, Prediction, app, build_model_request

JPEG = base64.b64encode(b'\xff\xd8sample\xff\xd9').decode()
def payload():
    return {'request_id':'a'*32,'attempt_id':'b'*32,'frames':[{'t_ms':0,'jpeg_base64':JPEG},{'t_ms':500,'jpeg_base64':JPEG}]}

def test_target_blind_allowlist():
    a=build_model_request(AnalysisInput.model_validate(payload()))
    b=payload(); b['target']=18
    with pytest.raises(ValueError): AnalysisInput.model_validate(b)
    assert a == build_model_request(AnalysisInput.model_validate(payload()))
    assert len(a['input'][0]['content'])==5
    assert a['model']=='chat-latest'

def test_temporal_order_and_limits():
    p=payload(); p['frames'][1]['t_ms']=0
    with pytest.raises(ValueError): AnalysisInput.model_validate(p)
    p=payload(); p['frames']=[{'t_ms':i*125,'jpeg_base64':JPEG} for i in range(64)]
    assert len(AnalysisInput.model_validate(p).frames) == 64
    p['frames'].append({'t_ms':64*125,'jpeg_base64':JPEG})
    with pytest.raises(ValueError): AnalysisInput.model_validate(p)

def test_prediction_and_abstention():
    Prediction(status='predicted',intent_id=22,observable_evidence='two hands',alternatives=[],limitations=[])
    Prediction(status='insufficient_evidence',intent_id=None,observable_evidence='',alternatives=[],limitations=['no hands'])
    with pytest.raises(ValueError): Prediction(status='predicted',intent_id=23,observable_evidence='',alternatives=[],limitations=[])
    with pytest.raises(ValueError): Prediction(status='ambiguous',intent_id=1,observable_evidence='',alternatives=[],limitations=[])

def test_missing_key_visible(monkeypatch):
    monkeypatch.delenv('OPENAI_API_KEY',raising=False)
    client=TestClient(app)
    assert client.get('/health').json()['ready'] is False
    assert client.post('/analyze',json=payload()).status_code==503

def test_fake_model_replay_success(monkeypatch):
    import json
    import httpx
    import openai
    client_type = openai.AsyncOpenAI
    calls=[]
    def handle(request):
        calls.append(json.loads(request.content))
        prediction = dict(status='predicted', intent_id=3, observable_evidence='upward movement',
                          alternatives=[], limitations=[])
        message = dict(type='message', role='assistant', id='msg_test', status='completed',
                       content=[dict(type='output_text', text=json.dumps(prediction), annotations=[])])
        response = dict(type='response.completed', sequence_number=1,
                        response=dict(id='resp_test', status='completed', model='chat-latest', output=[message]))
        return httpx.Response(200, headers={'content-type':'text/event-stream'},
                              text=f'event: response.completed\ndata: {json.dumps(response)}\n\n')
    monkeypatch.setenv('OPENAI_API_KEY','fake-only')
    monkeypatch.setattr(openai,'AsyncOpenAI',lambda **kwargs:client_type(
        **kwargs, base_url='https://mock.invalid/v1', http_client=httpx.AsyncClient(transport=httpx.MockTransport(handle))))
    result=TestClient(app).post('/analyze',json=payload())
    assert result.status_code==200, result.text
    assert result.json()['result']['intent_id']==3
    assert len(calls)==1 and calls[0]['model']=='chat-latest'
    assert calls[0]['stream'] and calls[0]['store'] is False
    assert 'target' not in str(calls[0])

def test_catalog_matches_unity_source():
    import re
    from pathlib import Path
    from instant_backend.app import CATALOG
    source=(Path(__file__).parents[2]/'Assets/MotionMindQuest/Study/MemorabilityProtocol.cs').read_text()
    section=source.split('public static readonly string[] Prompts = {',1)[1].split('};',1)[0]
    assert [x['name'] for x in CATALOG] == re.findall(r'"([^"]+)"',section)
    assert [x['id'] for x in CATALOG] == list(range(1,23))
