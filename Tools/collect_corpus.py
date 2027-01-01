"""Streams a sample of open web text, spread evenly over each dataset, into <dir>/{en,he}.NN.zst.
Usage: collect_corpus.py <dir> [thousands of pages per language, default 600; accuracy is flat from 100 up].  Needs: pip install pyarrow huggingface_hub
Sources: FineWeb (English) and FineWeb-2 (Hebrew) by Hugging Face, ODC-By 1.0."""
import sys, time
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor, as_completed
from pathlib import Path
import pyarrow as pa, pyarrow.parquet as pq
from huggingface_hub import HfFileSystem

SOURCES = {"en": "datasets/HuggingFaceFW/fineweb/sample/10BT", "he": "datasets/HuggingFaceFW/fineweb-2/data/heb_Hebr/train"}
FILES, SHARDS = 5, 24

def save(lang, shard, groups, out):
    fs = HfFileSystem()
    meta = {f: pq.ParquetFile(fs.open(f)).metadata for f in {f for f, _ in groups}}
    def read(where):
        file, group = where
        for wait in (2, 4, 8, 0):
            try: return pq.ParquetFile(fs.open(file, block_size=4 << 20), metadata=meta[file]).read_row_group(group, columns=["text"])["text"].to_pylist()
            except OSError: time.sleep(wait)
        return []
    size = 0
    with pa.CompressedOutputStream(str(out / f"{lang}.{shard:02d}.zst"), "zstd") as sink, ThreadPoolExecutor(6) as pool:
        for pages in pool.map(read, groups):
            for page in pages: size += len(page); sink.write((page + "\n").encode())
    return lang, shard, size

if __name__ == "__main__":
    out, per_file = Path(sys.argv[1]), int(sys.argv[2] if len(sys.argv) > 2 else 600) // FILES
    out.mkdir(parents=True, exist_ok=True)
    fs, jobs = HfFileSystem(), []
    for lang, folder in SOURCES.items():
        groups = []
        for file in sorted(f for f in fs.ls(folder, detail=False) if f.endswith(".parquet"))[:FILES]:
            n = pq.ParquetFile(fs.open(file)).metadata.num_row_groups
            groups += [(file, int((i + 0.5) * n / per_file)) for i in range(per_file)]
        jobs += [(lang, k, groups[k::SHARDS], out) for k in range(SHARDS) if groups[k::SHARDS]]
    with ProcessPoolExecutor(6) as pool:
        for done in as_completed([pool.submit(save, *job) for job in jobs]):
            lang, shard, size = done.result()
            print(f"{lang} {shard}: {size / 1e6:.0f}M characters", flush=True)
