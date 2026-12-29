"""Local, read-only OCR worker. One JSON request/response per line; no game input."""
import json
import sys
from pathlib import Path

sys.stdin.reconfigure(encoding='utf-8')
sys.stdout.reconfigure(encoding='utf-8')

import numpy as np
import onnxruntime as ort
from PIL import Image, ImageEnhance
from rapidocr_onnxruntime import RapidOCR

ort.set_default_logger_severity(3)
ort.disable_telemetry_events()
engine = RapidOCR(intra_op_num_threads=2, inter_op_num_threads=2)
image = None
image_path = None
for line in sys.stdin:
    request = {}
    try:
        request = json.loads(line)
        path = str(Path(request['path']).resolve())
        if path != image_path:
            if image is not None:
                image.close()
                image_path = None
            with Image.open(path) as source:
                if source.width * source.height > 40_000_000:
                    raise ValueError('Image exceeds 40 megapixels')
                image = source.convert('RGB')
            image_path = path
        x, y, width, height = request['region']
        scale = float(request.get('scale', 1))
        if not (0 <= x < image.width and 0 <= y < image.height and width > 0 and height > 0
                and x + width <= image.width and y + height <= image.height and 1 <= scale <= 4):
            raise ValueError('Invalid crop')
        with image.crop((x, y, x + width, y + height)) as original:
            with ImageEnhance.Brightness(original).enhance(2 if request.get('brighten', False) else 1) as prepared:
                with prepared.resize((round(width * scale), round(height * scale)), Image.Resampling.LANCZOS) as crop:
                    result, _ = engine(np.array(crop), use_cls=False)
        words = []
        for box, text, score in result or []:
            xs, ys = [p[0] for p in box], [p[1] for p in box]
            words.append(dict(Text=text, X=x + min(xs)/scale, Y=y + min(ys)/scale,
                              Width=(max(xs)-min(xs))/scale, Height=(max(ys)-min(ys))/scale,
                              Score=float(score)))
        response = dict(id=request['id'], words=words)
    except Exception as error:
        response = dict(id=request.get('id'), error=str(error))
    print(json.dumps(response, ensure_ascii=False), flush=True)
