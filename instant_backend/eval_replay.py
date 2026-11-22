"""Explicit opt-in evaluation of saved attempts against the running local bridge."""
import argparse
import base64
import json
import uuid
from pathlib import Path
from urllib.request import Request, urlopen
from instant_backend.app import MAX_FRAMES


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('manifest', help='JSON list of {clip_directory, evaluator_target_id}')
    parser.add_argument('output', help='local JSONL output')
    parser.add_argument('--url', default='http://127.0.0.1:8765/analyze')
    parser.add_argument('--max-frames', type=int, default=20)
    args = parser.parse_args()
    entries = json.loads(Path(args.manifest).read_text())
    if not 2 <= args.max_frames <= MAX_FRAMES:
        parser.error(f'max-frames must be 2..{MAX_FRAMES}')
    with Path(args.output).open('w') as out:
        for entry in entries:
            directory = Path(entry['clip_directory'])
            clip = json.loads((directory/'clip.json').read_text())
            frames = clip['frames']
            count = min(args.max_frames, len(frames))
            if count < 2:
                raise ValueError('Clip needs at least two frames')
            selected = [frames[round(i*(len(frames)-1)/(count-1))] for i in range(count)]
            start = selected[0]['monotonicMs']
            # Only opaque fresh IDs and images/times enter the HTTP request.
            payload = {'request_id':uuid.uuid4().hex,'attempt_id':uuid.uuid4().hex,
                       'frames':[{'t_ms':round(f['monotonicMs']-start),
                                  'jpeg_base64':base64.b64encode((directory/f['file']).read_bytes()).decode()}
                                 for f in selected]}
            request = Request(args.url, data=json.dumps(payload).encode(), headers={'Content-Type':'application/json'})
            with urlopen(request, timeout=75) as response:
                result = json.load(response)
            out.write(json.dumps({'clip_directory':str(directory),
                                  'evaluator_target_id':entry.get('evaluator_target_id'),
                                  'response':result})+'\n')
            out.flush()

if __name__ == '__main__':
    main()
