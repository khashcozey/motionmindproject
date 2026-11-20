"""Local, target-blind Quest gesture inference service. No call occurs on startup."""
from __future__ import annotations
import base64
import hashlib
import json
import logging
import os
import time
from pathlib import Path
from typing import Literal, Optional

from fastapi import FastAPI, HTTPException, Request
from fastapi.responses import JSONResponse
from pydantic import BaseModel, ConfigDict, Field, model_validator

CATALOG = json.loads((Path(__file__).parent / 'catalog.json').read_text())
IDS = {x['id'] for x in CATALOG}
MODEL = 'chat-latest'
PROMPT_VERSION = 'semantic-v1'
PROMPT = ('Infer the semantic command intended by the visible physical hand configuration and movement. '
          'Use only the ordered camera frames and the complete candidate catalog. A single frame or absent hand may be insufficient. '
          'Do not guess when evidence is ambiguous or absent. Give only a short description of observable evidence, not reasoning. '
          'The current requested command is unknown to you. Candidate catalog: ' + json.dumps(CATALOG, separators=(',', ':')))
PROMPT_SHA256 = hashlib.sha256(PROMPT.encode()).hexdigest()
MAX_FRAMES = 64
MAX_IMAGE_BYTES = 450_000
MAX_BODY = 8_000_000
MAX_CLIP_BYTES = 5_000_000

class Frame(BaseModel):
    model_config = ConfigDict(extra='forbid')
    t_ms: int = Field(ge=0, le=120_000)
    jpeg_base64: str = Field(min_length=10, max_length=600_000)

class AnalysisInput(BaseModel):
    model_config = ConfigDict(extra='forbid')
    request_id: str = Field(pattern=r'^[0-9a-f]{32}$')
    attempt_id: str = Field(pattern=r'^[0-9a-f]{32}$')
    frames: list[Frame] = Field(min_length=2, max_length=MAX_FRAMES)

    @model_validator(mode='after')
    def validate_frames(self):
        times = [f.t_ms for f in self.frames]
        if times[0] != 0 or any(b <= a for a,b in zip(times,times[1:])):
            raise ValueError('Frame timestamps must start at zero and strictly increase')
        clip_bytes = 0
        for f in self.frames:
            try:
                data = base64.b64decode(f.jpeg_base64, validate=True)
            except Exception as exc:
                raise ValueError('Invalid base64 image') from exc
            if len(data) > MAX_IMAGE_BYTES or not data.startswith(b'\xff\xd8') or not data.endswith(b'\xff\xd9'):
                raise ValueError('Expected bounded JPEG image')
            clip_bytes += len(data)
        if clip_bytes > MAX_CLIP_BYTES:
            raise ValueError('Clip exceeds JPEG payload limit')
        return self

class Prediction(BaseModel):
    model_config = ConfigDict(extra='forbid')
    status: Literal['predicted','ambiguous','insufficient_evidence']
    intent_id: Optional[int]
    observable_evidence: str = Field(max_length=300)
    alternatives: list[int] = Field(max_length=3)
    limitations: list[str] = Field(max_length=3)

    @model_validator(mode='after')
    def check_intent(self):
        if self.status == 'predicted' and self.intent_id not in IDS:
            raise ValueError('Predicted status requires a catalog intent')
        if self.status != 'predicted' and self.intent_id is not None:
            raise ValueError('Abstention must have null intent')
        if any(i not in IDS for i in self.alternatives) or len(set(self.alternatives)) != len(self.alternatives):
            raise ValueError('Invalid alternative')
        if self.intent_id in self.alternatives:
            raise ValueError('Prediction duplicated in alternatives')
        return self

def build_model_request(inp: AnalysisInput):
    # Strict allowlist. No study state, condition, target, schedule, filename, or local path.
    content = [{'type':'input_text','text':PROMPT}]
    for frame in inp.frames:
        content.append({'type':'input_text','text':f'Frame at +{frame.t_ms} ms'})
        content.append({'type':'input_image','image_url':'data:image/jpeg;base64,'+frame.jpeg_base64,'detail':'high'})
    return {'model':MODEL,'input':[{'role':'user','content':content}],
            'text':{'format':{'type':'json_schema','name':'gesture_intent','strict':True,
                    'schema':Prediction.model_json_schema()}},'max_output_tokens':300,'store':False}

async def read_model_response(client, inp: AnalysisInput):
    stream = await client.responses.create(**build_model_request(inp), stream=True)
    async with stream:
        async for event in stream:
            if event.type in {'response.completed', 'response.failed', 'response.incomplete'}:
                return event.response
    raise HTTPException(502, 'Model response stream closed before completion')

app = FastAPI(title='MotionMind Instant bridge')
from asyncio import Semaphore
slots = Semaphore(1)

@app.middleware('http')
async def limit_body(request: Request, call_next):
    length = request.headers.get('content-length')
    if length and int(length) > MAX_BODY:
        return JSONResponse({'detail':'Request too large'}, status_code=413)
    if request.method == 'POST' and len(await request.body()) > MAX_BODY:
        return JSONResponse({'detail':'Request too large'}, status_code=413)
    return await call_next(request)

@app.get('/health')
def health():
    return {'ready':bool(os.getenv('OPENAI_API_KEY')),'model':MODEL,
            'reason':None if os.getenv('OPENAI_API_KEY') else 'OPENAI_API_KEY missing',
            'prompt_version':PROMPT_VERSION,'prompt_sha256':PROMPT_SHA256,'prompt':PROMPT,'catalog':CATALOG}

@app.post('/analyze')
async def analyze(inp: AnalysisInput):
    if not os.getenv('OPENAI_API_KEY'):
        raise HTTPException(503, 'OPENAI_API_KEY missing')
    if slots.locked():
        raise HTTPException(429, 'Analysis already running')
    import openai
    async with slots:
        started = time.monotonic()
        attempts = 0
        async with openai.AsyncOpenAI(timeout=45.0, max_retries=0) as client:
            for attempt in range(2):
                attempts += 1
                try:
                    response = await read_model_response(client, inp)
                    break
                except openai.AuthenticationError as exc:
                    raise HTTPException(401, 'OpenAI credentials rejected') from exc
                except openai.PermissionDeniedError as exc:
                    raise HTTPException(403, 'Model inaccessible to this account') from exc
                except openai.BadRequestError as exc:
                    raise HTTPException(422, 'Model or request unsupported: '+str(exc)[:250]) from exc
                except openai.RateLimitError as exc:
                    if attempt: raise HTTPException(429, 'OpenAI rate limit') from exc
                except (openai.APITimeoutError,openai.APIConnectionError,openai.InternalServerError) as exc:
                    if attempt: raise HTTPException(502, 'OpenAI network, timeout, or server error') from exc
                logging.warning('OpenAI transient failure; retry attempt %s for request %s', attempts + 1, inp.request_id)
                import asyncio
                await asyncio.sleep(0.5)
        if response.status != 'completed':
            raise HTTPException(502, 'Incomplete model response')
        if any(getattr(part,'type',None)=='refusal' for item in response.output for part in getattr(item,'content',[])):
            raise HTTPException(422, 'Model refused the request')
        try:
            result = Prediction.model_validate_json(response.output_text)
        except Exception as exc:
            raise HTTPException(502, 'Malformed or invalid model result') from exc
        usage = response.usage.model_dump() if response.usage else None
        return {'request_id':inp.request_id,'attempt_id':inp.attempt_id,'result':result.model_dump(),
                'requested_model':MODEL,'returned_model':response.model,'response_id':response.id,
                'system_fingerprint':getattr(response,'system_fingerprint',None),
                'usage':usage,'network_inference_ms':round((time.monotonic()-started)*1000),
                'retry_count':attempts-1,'prompt_version':PROMPT_VERSION,'prompt_sha256':PROMPT_SHA256,'prompt':PROMPT,'catalog':CATALOG}
