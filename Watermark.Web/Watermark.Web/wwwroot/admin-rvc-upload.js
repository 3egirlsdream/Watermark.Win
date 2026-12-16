/* admin-rvc-upload.js
 * Browser-side RVCS1 (AES-256-GCM chunked) packager + Qiniu Cloud direct uploader
 * Reuses MacExplorer developer.js FormData/XHR direct upload protocol so zero media/model bytes pass through Watermark.Web or Server.NetCore.
 */
(function (global) {
    'use strict';

    const CHUNK_SIZE = 4194304; // 4 MiB (must match RvcStoreCrypto.cs & engine/store_crypto.py)
    const TEXT_ENCODER = new TextEncoder();

    // --- CRC-32 (IEEE 802.3) ---
    const CRC32_TABLE = new Uint32Array(256);
    for (let i = 0; i < 256; i++) {
        let c = i;
        for (let k = 0; k < 8; k++) {
            c = (c & 1) ? (0xEDB88320 ^ (c >>> 1)) : (c >>> 1);
        }
        CRC32_TABLE[i] = c >>> 0;
    }

    function crc32Update(crc, bytes) {
        let c = crc ^ 0xFFFFFFFF;
        for (let i = 0; i < bytes.length; i++) {
            c = CRC32_TABLE[(c ^ bytes[i]) & 0xFF] ^ (c >>> 8);
        }
        return (c ^ 0xFFFFFFFF) >>> 0;
    }

    async function computeBlobCrc32(blob) {
        let crc = 0;
        let offset = 0;
        while (offset < blob.size) {
            const end = Math.min(offset + CHUNK_SIZE, blob.size);
            const buf = await blob.slice(offset, end).arrayBuffer();
            crc = crc32Update(crc, new Uint8Array(buf));
            offset = end;
        }
        return crc >>> 0;
    }

    // --- Streaming SHA-256 (FIPS 180-4) so 200MB+ encrypted packages never duplicate in RAM ---
    const SHA256_K = new Uint32Array([
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
    ]);

    class Sha256Streamer {
        constructor() {
            this.h = new Uint32Array([
                0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a,
                0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19
            ]);
            this.w = new Uint32Array(64);
            this.buf = new Uint8Array(64);
            this.bufLen = 0;
            this.totalBytes = 0;
        }

        _processBlock(block, offset) {
            const w = this.w;
            for (let i = 0; i < 16; i++) {
                const j = offset + i * 4;
                w[i] = ((block[j] << 24) | (block[j + 1] << 16) | (block[j + 2] << 8) | block[j + 3]) >>> 0;
            }
            for (let i = 16; i < 64; i++) {
                const s0 = ((w[i - 15] >>> 7) | (w[i - 15] << 25)) ^ ((w[i - 15] >>> 18) | (w[i - 15] << 14)) ^ (w[i - 15] >>> 3);
                const s1 = ((w[i - 2] >>> 17) | (w[i - 2] << 15)) ^ ((w[i - 2] >>> 19) | (w[i - 2] << 13)) ^ (w[i - 2] >>> 10);
                w[i] = (w[i - 16] + s0 + w[i - 7] + s1) >>> 0;
            }

            let a = this.h[0], b = this.h[1], c = this.h[2], d = this.h[3];
            let e = this.h[4], f = this.h[5], g = this.h[6], h = this.h[7];

            for (let i = 0; i < 64; i++) {
                const S1 = ((e >>> 6) | (e << 26)) ^ ((e >>> 11) | (e << 21)) ^ ((e >>> 25) | (e << 7));
                const ch = (e & f) ^ ((~e) & g);
                const temp1 = (h + S1 + ch + SHA256_K[i] + w[i]) >>> 0;
                const S0 = ((a >>> 2) | (a << 30)) ^ ((a >>> 13) | (a << 19)) ^ ((a >>> 22) | (a << 10));
                const maj = (a & b) ^ (a & c) ^ (b & c);
                const temp2 = (S0 + maj) >>> 0;

                h = g; g = f; f = e; e = (d + temp1) >>> 0;
                d = c; c = b; b = a; a = (temp1 + temp2) >>> 0;
            }

            this.h[0] = (this.h[0] + a) >>> 0;
            this.h[1] = (this.h[1] + b) >>> 0;
            this.h[2] = (this.h[2] + c) >>> 0;
            this.h[3] = (this.h[3] + d) >>> 0;
            this.h[4] = (this.h[4] + e) >>> 0;
            this.h[5] = (this.h[5] + f) >>> 0;
            this.h[6] = (this.h[6] + g) >>> 0;
            this.h[7] = (this.h[7] + h) >>> 0;
        }

        update(bytes) {
            let off = 0;
            this.totalBytes += bytes.length;
            if (this.bufLen > 0) {
                const take = Math.min(64 - this.bufLen, bytes.length);
                this.buf.set(bytes.subarray(0, take), this.bufLen);
                this.bufLen += take;
                off += take;
                if (this.bufLen === 64) {
                    this._processBlock(this.buf, 0);
                    this.bufLen = 0;
                }
            }
            while (off + 64 <= bytes.length) {
                this._processBlock(bytes, off);
                off += 64;
            }
            if (off < bytes.length) {
                this.buf.set(bytes.subarray(off), 0);
                this.bufLen = bytes.length - off;
            }
        }

        hexUpper() {
            const bitLenHigh = Math.floor(this.totalBytes / 0x20000000) >>> 0;
            const bitLenLow = ((this.totalBytes << 3) >>> 0);
            const padLen = ((56 - (this.bufLen + 1)) % 64 + 64) % 64;
            const pad = new Uint8Array(1 + padLen + 8);
            pad[0] = 0x80;
            const view = new DataView(pad.buffer);
            view.setUint32(1 + padLen, bitLenHigh, false);
            view.setUint32(1 + padLen + 4, bitLenLow, false);
            this.update(pad);

            let hex = '';
            for (let i = 0; i < 8; i++) {
                hex += this.h[i].toString(16).padStart(8, '0');
            }
            return hex.toUpperCase();
        }
    }

    // --- Uncompressed (Store) ZIP Builder for model.pth + model.index ---
    function buildLocalHeader(nameBytes, crc32, size) {
        const buf = new ArrayBuffer(30 + nameBytes.length);
        const dv = new DataView(buf);
        const u8 = new Uint8Array(buf);
        dv.setUint32(0, 0x04034b50, true);
        dv.setUint16(4, 20, true);      // version needed 2.0
        dv.setUint16(6, 0x0800, true);  // UTF-8 flag
        dv.setUint16(8, 0, true);       // compression: 0 (STORE)
        dv.setUint16(10, 0, true);      // mod time
        dv.setUint16(12, 0x5421, true); // mod date
        dv.setUint32(14, crc32 >>> 0, true);
        dv.setUint32(18, size >>> 0, true);
        dv.setUint32(22, size >>> 0, true);
        dv.setUint16(26, nameBytes.length, true);
        dv.setUint16(28, 0, true);
        u8.set(nameBytes, 30);
        return u8;
    }

    function buildCentralHeader(nameBytes, crc32, size, localOffset) {
        const buf = new ArrayBuffer(46 + nameBytes.length);
        const dv = new DataView(buf);
        const u8 = new Uint8Array(buf);
        dv.setUint32(0, 0x02014b50, true);
        dv.setUint16(4, 20, true);      // version made by
        dv.setUint16(6, 20, true);      // version needed
        dv.setUint16(8, 0x0800, true);  // UTF-8 flag
        dv.setUint16(10, 0, true);      // STORE
        dv.setUint16(12, 0, true);
        dv.setUint16(14, 0x5421, true);
        dv.setUint32(16, crc32 >>> 0, true);
        dv.setUint32(20, size >>> 0, true);
        dv.setUint32(24, size >>> 0, true);
        dv.setUint16(28, nameBytes.length, true);
        dv.setUint16(30, 0, true);
        dv.setUint16(32, 0, true);
        dv.setUint16(34, 0, true);
        dv.setUint16(36, 0, true);
        dv.setUint32(38, 0, true);
        dv.setUint32(42, localOffset >>> 0, true);
        u8.set(nameBytes, 46);
        return u8;
    }

    function buildEocd(entryCount, cdSize, cdOffset) {
        const buf = new ArrayBuffer(22);
        const dv = new DataView(buf);
        dv.setUint32(0, 0x06054b50, true);
        dv.setUint16(4, 0, true);
        dv.setUint16(6, 0, true);
        dv.setUint16(8, entryCount, true);
        dv.setUint16(10, entryCount, true);
        dv.setUint32(12, cdSize >>> 0, true);
        dv.setUint32(16, cdOffset >>> 0, true);
        dv.setUint16(20, 0, true);
        return new Uint8Array(buf);
    }

    function bytesToBase64(bytes) {
        let bin = '';
        for (let i = 0; i < bytes.length; i++) {
            bin += String.fromCharCode(bytes[i]);
        }
        return btoa(bin);
    }

    async function buildPlainZipBlob(modelBlob, indexBlob, onProgress) {
        if (onProgress) onProgress(5, '正在计算模型与索引校验值…');
        const modelName = TEXT_ENCODER.encode('model.pth');
        const indexName = TEXT_ENCODER.encode('model.index');
        const modelCrc = await computeBlobCrc32(modelBlob);
        if (onProgress) onProgress(18, '正在计算索引校验值…');
        const indexCrc = await computeBlobCrc32(indexBlob);

        const lh1 = buildLocalHeader(modelName, modelCrc, modelBlob.size);
        const offset2 = lh1.length + modelBlob.size;
        const lh2 = buildLocalHeader(indexName, indexCrc, indexBlob.size);
        const cdOffset = offset2 + lh2.length + indexBlob.size;

        const cd1 = buildCentralHeader(modelName, modelCrc, modelBlob.size, 0);
        const cd2 = buildCentralHeader(indexName, indexCrc, indexBlob.size, offset2);
        const cdSize = cd1.length + cd2.length;
        const eocd = buildEocd(2, cdSize, cdOffset);

        return new Blob([lh1, modelBlob, lh2, indexBlob, cd1, cd2, eocd], { type: 'application/zip' });
    }

    function estimateMaxRvcmSize(modelSize, indexSize) {
        const plainEstimate = modelSize + indexSize + 1024;
        const chunks = Math.max(1, Math.ceil(plainEstimate / CHUNK_SIZE));
        return plainEstimate + chunks * 20 + 2048;
    }

    // --- RVCS1 AES-256-GCM Chunked Encryption (matches RvcStoreCrypto.cs & engine/store_crypto.py) ---
    async function encryptRvcmPackage(modelBlob, indexBlob, modelId, revision, onProgress, isCancelled) {
        const webCrypto = global.crypto;
        if (!webCrypto || !webCrypto.subtle) {
            throw new Error('当前浏览器环境不支持 WebCrypto 加密，请使用 HTTPS 或现代浏览器。');
        }

        const plainZip = await buildPlainZipBlob(modelBlob, indexBlob, onProgress);
        if (isCancelled && isCancelled()) throw new Error('已取消上传');

        const plainSize = plainZip.size;
        const rawKey = new Uint8Array(32);
        webCrypto.getRandomValues(rawKey);
        const noncePrefix = new Uint8Array(8);
        webCrypto.getRandomValues(noncePrefix);

        const cryptoKey = await webCrypto.subtle.importKey(
            'raw',
            rawKey,
            { name: 'AES-GCM' },
            false,
            ['encrypt']
        );

        const headerObj = {
            modelId,
            revision,
            chunkSize: CHUNK_SIZE,
            noncePrefix: bytesToBase64(noncePrefix),
            plainSize
        };
        const headerBytes = TEXT_ENCODER.encode(JSON.stringify(headerObj));
        const magic = new Uint8Array([0x52, 0x56, 0x43, 0x53, 0x31, 0x0A]); // "RVCS1\n"
        const headerLenBuf = new Uint8Array(4);
        new DataView(headerLenBuf.buffer).setUint32(0, headerBytes.length, true);

        const hasher = new Sha256Streamer();
        hasher.update(magic);
        hasher.update(headerLenBuf);
        hasher.update(headerBytes);

        const outParts = [magic, headerLenBuf, headerBytes];
        let offset = 0;
        let chunkIndex = 0;

        while (offset < plainSize) {
            if (isCancelled && isCancelled()) {
                rawKey.fill(0);
                throw new Error('已取消上传');
            }
            const len = Math.min(CHUNK_SIZE, plainSize - offset);
            const plainChunk = await plainZip.slice(offset, offset + len).arrayBuffer();

            const nonce = new Uint8Array(12);
            nonce.set(noncePrefix, 0);
            new DataView(nonce.buffer).setUint32(8, chunkIndex, false); // Big-Endian chunk index

            const aad = TEXT_ENCODER.encode(`RVCS1|${modelId}|${revision}|${chunkIndex}|${plainSize}`);
            const cipherWithTag = new Uint8Array(
                await webCrypto.subtle.encrypt(
                    { name: 'AES-GCM', iv: nonce, additionalData: aad, tagLength: 128 },
                    cryptoKey,
                    plainChunk
                )
            );

            const chunkLenBuf = new Uint8Array(4);
            new DataView(chunkLenBuf.buffer).setUint32(0, len, true); // Little-Endian plain chunk length

            hasher.update(chunkLenBuf);
            hasher.update(cipherWithTag);
            outParts.push(chunkLenBuf, cipherWithTag);

            offset += len;
            chunkIndex++;
            if (onProgress) {
                const pct = 25 + Math.round((offset / plainSize) * 75);
                onProgress(pct, `浏览器端 AES-256-GCM 加密中 (${Math.round((offset / plainSize) * 100)}%)`);
            }
        }

        const contentKeyBase64 = bytesToBase64(rawKey);
        rawKey.fill(0);

        const rvcmBlob = new Blob(outParts, { type: 'application/octet-stream' });
        return {
            blob: rvcmBlob,
            contentKeyBase64,
            packageSize: rvcmBlob.size,
            packageSha256: hasher.hexUpper(),
            modelSize: modelBlob.size,
            indexSize: indexBlob.size
        };
    }

    // --- State & Browser UI Helpers ---
    let activeXhr = null;
    let cancelRequested = false;
    const previewObjectUrls = { cover: null, preview: null };
    let activeRowAudio = null;

    function revokePreviewUrl(kind) {
        if (previewObjectUrls[kind]) {
            try { URL.revokeObjectURL(previewObjectUrls[kind]); } catch { }
            previewObjectUrls[kind] = null;
        }
    }

    function getInputFile(inputId) {
        const el = document.getElementById(inputId);
        return el && el.files && el.files.length > 0 ? el.files[0] : null;
    }

    function getFileExtension(name) {
        if (!name) return '';
        const idx = name.lastIndexOf('.');
        return idx >= 0 ? name.slice(idx).toLowerCase() : '';
    }

    async function detectIndexVersion(file) {
        try {
            if (!file || file.size < 8) return '';
            const buf = await file.slice(0, 8).arrayBuffer();
            const dv = new DataView(buf);
            const dim = dv.getInt32(4, true);
            if (dim === 256) return 'v1';
            if (dim === 768) return 'v2';
            return '';
        } catch {
            return '';
        }
    }

    // Reuses MacExplorer developer.js FormData/XMLHttpRequest direct upload protocol
    function uploadTicketToQiniu(ticket, fileOrBlob, fileName, onProgress) {
        return new Promise((resolve, reject) => {
            if (cancelRequested) {
                reject(new Error('已取消上传'));
                return;
            }
            const xhr = new XMLHttpRequest();
            activeXhr = xhr;
            xhr.open('POST', ticket.uploadUrl);
            xhr.timeout = 10 * 60 * 1000;
            xhr.upload.onprogress = (event) => {
                if (event.lengthComputable && onProgress) {
                    onProgress(event.loaded, event.total);
                }
            };
            xhr.onload = () => {
                if (activeXhr === xhr) activeXhr = null;
                if (xhr.status >= 200 && xhr.status < 300) {
                    resolve();
                } else {
                    let reason = `HTTP ${xhr.status}`;
                    try {
                        const parsed = JSON.parse(xhr.responseText);
                        if (parsed && parsed.error) reason = parsed.error;
                    } catch { }
                    reject(new Error(`七牛云上传失败 (${reason})`));
                }
            };
            xhr.onerror = () => {
                if (activeXhr === xhr) activeXhr = null;
                reject(new Error('七牛云直传网络中断，请检查网络或跨域配置后重试'));
            };
            xhr.ontimeout = () => {
                if (activeXhr === xhr) activeXhr = null;
                reject(new Error('七牛云直传超时，请重试'));
            };
            xhr.onabort = () => {
                if (activeXhr === xhr) activeXhr = null;
                reject(new Error('已取消上传'));
            };
            const data = new FormData();
            data.append('token', ticket.token);
            data.append('key', ticket.key);
            data.append('file', fileOrBlob, fileName || ticket.fileName || 'upload.bin');
            xhr.send(data);
        });
    }

    const api = {
        // Expose crypto helper for automated cross-language interop verification
        encryptRvcmPackage,
        estimateMaxRvcmSize,

        clearFiles(ids) {
            for (const id of ids || []) {
                const el = document.getElementById(id);
                if (el) el.value = '';
            }
            revokePreviewUrl('cover');
            revokePreviewUrl('preview');
        },

        async inspectSelectedFiles(ids) {
            const modelFile = getInputFile(ids.model);
            const indexFile = getInputFile(ids.index);
            const coverFile = getInputFile(ids.cover);
            const previewFile = getInputFile(ids.preview);

            let detectedVersion = '';
            if (indexFile) {
                detectedVersion = await detectIndexVersion(indexFile);
            }

            revokePreviewUrl('cover');
            let coverPreviewUrl = '';
            if (coverFile) {
                coverPreviewUrl = URL.createObjectURL(coverFile);
                previewObjectUrls.cover = coverPreviewUrl;
            }

            revokePreviewUrl('preview');
            let audioPreviewUrl = '';
            if (previewFile) {
                audioPreviewUrl = URL.createObjectURL(previewFile);
                previewObjectUrls.preview = audioPreviewUrl;
            }

            const hasModel = !!modelFile;
            const hasIndex = !!indexFile;

            return {
                hasModel,
                modelName: modelFile ? modelFile.name : '',
                modelSize: modelFile ? modelFile.size : 0,
                modelExt: modelFile ? getFileExtension(modelFile.name) : '',
                hasIndex,
                indexName: indexFile ? indexFile.name : '',
                indexSize: indexFile ? indexFile.size : 0,
                indexExt: indexFile ? getFileExtension(indexFile.name) : '',
                detectedVersion,
                estimatedPackageSize: hasModel && hasIndex ? estimateMaxRvcmSize(modelFile.size, indexFile.size) : 0,
                hasCover: !!coverFile,
                coverName: coverFile ? coverFile.name : '',
                coverSize: coverFile ? coverFile.size : 0,
                coverExt: coverFile ? getFileExtension(coverFile.name) : '',
                coverPreviewUrl,
                hasPreview: !!previewFile,
                previewName: previewFile ? previewFile.name : '',
                previewSize: previewFile ? previewFile.size : 0,
                previewExt: previewFile ? getFileExtension(previewFile.name) : '',
                audioPreviewUrl
            };
        },

        async readTextFile(inputId) {
            const file = getInputFile(inputId);
            if (!file) return null;
            if (file.size > 262144) throw new Error('参数 JSON 文件过大（最大 256 KB）');
            return await file.text();
        },

        cancelUpload() {
            cancelRequested = true;
            if (activeXhr) {
                try { activeXhr.abort(); } catch { }
                activeXhr = null;
            }
        },

        async encryptAndUpload(config, dotNetRef) {
            cancelRequested = false;
            const report = async (stage, percent, detail) => {
                if (dotNetRef) {
                    try {
                        await dotNetRef.invokeMethodAsync('OnUploadProgress', stage, Math.max(0, Math.min(100, Math.round(percent))), detail || '');
                    } catch { }
                }
            };

            const modelFile = config.packageTicket ? getInputFile(config.ids.model) : null;
            const indexFile = config.packageTicket ? getInputFile(config.ids.index) : null;
            const coverFile = config.coverTicket ? getInputFile(config.ids.cover) : null;
            const previewFile = config.previewTicket ? getInputFile(config.ids.preview) : null;

            const result = {
                packageUrl: '',
                packageSize: 0,
                packageSha256: '',
                modelSize: 0,
                indexSize: 0,
                contentKeyBase64: '',
                coverUrl: '',
                coverName: '',
                previewUrl: '',
                previewName: ''
            };

            let rvcmData = null;
            if (config.packageTicket) {
                if (!modelFile || !indexFile) {
                    throw new Error('未找到本地选中的 .pth 或 .index 文件，请重新选择');
                }
                await report('encrypt', 5, '正在浏览器本地打包并加密音色模型…');
                let lastReported = 0;
                rvcmData = await encryptRvcmPackage(
                    modelFile,
                    indexFile,
                    config.modelId,
                    config.revision,
                    (pct, text) => {
                        const now = Date.now();
                        if (now - lastReported >= 120 || pct >= 100) {
                            lastReported = now;
                            report('encrypt', pct, text);
                        }
                    },
                    () => cancelRequested
                );
                if (cancelRequested) throw new Error('已取消上传');
            }

            const uploadTasks = [];
            if (config.coverTicket && coverFile) {
                uploadTasks.push({ label: '封面图片', ticket: config.coverTicket, file: coverFile, name: config.coverTicket.fileName, kind: 'cover' });
            }
            if (config.previewTicket && previewFile) {
                uploadTasks.push({ label: '试听音频', ticket: config.previewTicket, file: previewFile, name: config.previewTicket.fileName, kind: 'preview' });
            }
            if (config.packageTicket && rvcmData) {
                uploadTasks.push({ label: '加密音色包 (.rvcm)', ticket: config.packageTicket, file: rvcmData.blob, name: 'content.rvcm', kind: 'package' });
            }

            const totalBytes = uploadTasks.reduce((sum, t) => sum + (t.file.size || 0), 0) || 1;
            let completedBytes = 0;

            for (const task of uploadTasks) {
                if (cancelRequested) throw new Error('已取消上传');
                let lastTick = 0;
                await report('upload', (completedBytes / totalBytes) * 100, `正在直传${task.label}至七牛云…`);
                await uploadTicketToQiniu(task.ticket, task.file, task.name, (loaded, total) => {
                    const now = Date.now();
                    if (now - lastTick >= 120 || loaded >= total) {
                        lastTick = now;
                        const overall = ((completedBytes + loaded) / totalBytes) * 100;
                        const itemPct = total > 0 ? Math.round((loaded / total) * 100) : 0;
                        report('upload', overall, `正在直传${task.label}至七牛云 (${itemPct}%)`);
                    }
                });
                completedBytes += task.file.size || 0;

                if (task.kind === 'cover') {
                    result.coverUrl = task.ticket.downloadUrl;
                    result.coverName = task.ticket.fileName;
                } else if (task.kind === 'preview') {
                    result.previewUrl = task.ticket.downloadUrl;
                    result.previewName = task.ticket.fileName;
                } else if (task.kind === 'package') {
                    result.packageUrl = task.ticket.downloadUrl;
                    result.packageSize = rvcmData.packageSize;
                    result.packageSha256 = rvcmData.packageSha256;
                    result.modelSize = rvcmData.modelSize;
                    result.indexSize = rvcmData.indexSize;
                    result.contentKeyBase64 = rvcmData.contentKeyBase64;
                }
            }

            await report('save', 98, '文件直传完成，正在写入数据库…');
            return result;
        },

        playExclusiveAudio(audioEl) {
            if (activeRowAudio && activeRowAudio !== audioEl) {
                try { activeRowAudio.pause(); } catch { }
            }
            activeRowAudio = audioEl;
        }
    };

    global.wmRvcUpload = api;
    if (typeof module !== 'undefined' && module.exports) {
        module.exports = api;
    }
})(typeof window !== 'undefined' ? window : globalThis);
