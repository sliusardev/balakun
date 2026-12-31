"""Одноразовий інструмент розробника: граф енкодера голосу без ваг.

Ваги лишаються в офіційному voice_encoder.pt, програма читає їх сама (clone.py).
Потребує torch, torchaudio, onnx, librosa і вихідний код HolosTTS.
    python export_voice_encoder.py <тека HolosTTS> <voice_encoder.pt> <вихідна тека>
"""
import os
import sys
import types

import numpy as np
import onnx
import torch

sys.path.insert(0, sys.argv[1])
# енкодеру голосу transformers не потрібен, його імпортує лише текстовий енкодер
sys.modules["transformers"] = types.SimpleNamespace(AlbertConfig=None, AlbertModel=torch.nn.Module)
import torchaudio.models.conformer as conformer  # noqa: E402
from holos.models import VoiceEncoder  # noqa: E402

# у пакеті один запис без доповнення, тож маска зайва, а трасування зашило б її довжину
conformer._lengths_to_padding_mask = lambda lengths: None

torch.backends.mha.set_fastpath_enabled(False)
ve = VoiceEncoder(sys.argv[2], device="cpu")


class Wrap(torch.nn.Module):
    def __init__(self):
        super().__init__()
        self.style_encoder = ve.style_encoder
        self.prosodic_style_encoder = ve.prosodic_style_encoder

    def forward(self, mel, mel_cropped):
        # довжини не передаємо: у пакеті один запис без доповнення
        return torch.cat([self.style_encoder(mel, torch._shape_as_tensor(mel)[2:3]),
                          self.prosodic_style_encoder(mel_cropped, torch._shape_as_tensor(mel_cropped)[2:3])], -1)


w = Wrap().eval()
out = sys.argv[3]
torch.onnx.export(w, (torch.randn(1, 80, 400), torch.randn(1, 80, 300)), out + "/full.onnx", dynamo=False,
                  opset_version=17, do_constant_folding=False, input_names=["mel", "mel_cropped"],
                  output_names=["voice"], dynamic_axes={"mel": {2: "T"}, "mel_cropped": {2: "C"}})
m = onnx.load(out + "/full.onnx")
# трасування зашиває довжину запису (400 і 300 кадрів) у форми уваги, замінюємо її на -1
uses = {i for n in m.graph.node if n.op_type == "Unsqueeze" and "/self_attn/" in n.name for i in n.input}
fixed = 0
for n in m.graph.node:
    if n.op_type == "Constant" and n.output[0] in uses:
        value = onnx.numpy_helper.to_array(n.attribute[0].t)
        if value.size == 1 and int(value.reshape(-1)[0]) in (400, 300):
            n.attribute[0].t.CopyFrom(onnx.numpy_helper.from_array(np.full_like(value, -1)))
            fixed += 1
assert fixed == 24, fixed
state = w.state_dict()
kept = 0
for t in m.graph.initializer:
    if t.name in state and state[t.name].numel() > 64:
        assert tuple(t.dims) == tuple(state[t.name].shape), t.name
        t.ClearField("raw_data")
        t.data_location = onnx.TensorProto.EXTERNAL
        for k, v in (("location", "voice_encoder.pt"), ("offset", "0"), ("length", str(state[t.name].numel() * 4))):
            e = t.external_data.add()
            e.key, e.value = k, v
        kept += 1
open(out + "/graph.onnx", "wb").write(m.SerializeToString())
np.save(out + "/mel_filters.npy", ve.to_mel.mel_scale.fb.numpy().astype(np.float32))
os.remove(out + "/full.onnx")
print("зовнішніх ваг:", kept, "із", len(m.graph.initializer))
