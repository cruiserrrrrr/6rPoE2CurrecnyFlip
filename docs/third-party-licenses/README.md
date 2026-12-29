Bundled OCR components:

- RapidOCR `rapidocr-onnxruntime` 1.4.4, Apache-2.0: https://github.com/RapidAI/RapidOCR
- PaddleOCR PP-OCRv4 models (and optional v2 classifier distributed by RapidOCR), Apache-2.0: https://github.com/PaddlePaddle/PaddleOCR
- ONNX Runtime 1.19.2, MIT: https://github.com/microsoft/onnxruntime
- Python worker dependencies and their distribution notices are collected into `ocr-worker/licenses/` during packaging; exact versions and model SHA256 hashes are in `ocr-worker/build-manifest.json`.
- Tesseract .NET 5.2.0, Copyright 2012–2022 Charles Weld, Apache-2.0: https://github.com/charlesw/tesseract
- Tesseract OCR engine 5.2.0, Apache-2.0: https://github.com/tesseract-ocr/tesseract
- English tessdata_fast 4.1.0, Apache-2.0: https://github.com/tesseract-ocr/tessdata_fast/tree/4.1.0
- Leptonica 1.82.0, BSD: https://github.com/DanBloomberg/leptonica
- InteropDotNet, Copyright 2014 Andrey Akinshin, MIT: https://github.com/AndreyAkinshin/InteropDotNet

License texts accompany the program in this directory; the language model also includes its Apache-2.0 license in `tessdata/LICENSE`.
