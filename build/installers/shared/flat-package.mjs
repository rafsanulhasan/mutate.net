// Writes macOS installer packages (.pkg) on any system: a xar archive with, per component, a gzipped cpio archive and a
// "bill of materials". macOS has pkgbuild and productbuild for this; build/installers/build.sh runs on Linux.
import { createHash } from 'node:crypto';
import { lstatSync, readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { deflateSync, gzipSync } from 'node:zlib';

const directory = 0o040000, regular = 0o100000, rootUser = 0, adminGroup = 80;

/** Every folder and file below a folder: the folder itself as ".", then "./a", in the order of their names. */
function filesOf(root) {
  const found = [{ name: '.', path: root }];
  const visit = (folder, name) => {
    for (const entry of readdirSync(folder).sort()) {
      const child = { name: `${name}/${entry}`, path: join(folder, entry) };
      found.push(child);
      if (lstatSync(child.path).isDirectory()) visit(child.path, child.name);
    }
  };
  visit(root, '.');
  return found.map(({ name, path }) => {
    const stat = lstatSync(path);
    if (!stat.isDirectory() && !stat.isFile()) throw new Error(`Neither a file nor a folder: ${path}`);
    const data = stat.isFile() ? readFileSync(path) : Buffer.alloc(0);
    return { name, data, mode: (stat.isFile() ? regular : directory) | (stat.mode & 0o777), time: Math.floor(stat.mtimeMs / 1000) };
  });
}

/** The portable ASCII format ("odc") that pkgbuild uses. */
function cpio(files) {
  const octal = (value, length) => value.toString(8).padStart(length, '0');
  const entry = (name, data, inode, mode, links, time) => [Buffer.from('070707' + octal(0, 6) + octal(inode, 6) + octal(mode, 6)
    + octal(rootUser, 6) + octal(adminGroup, 6) + octal(links, 6) + octal(0, 6) + octal(time, 11)
    + octal(Buffer.byteLength(name) + 1, 6) + octal(data.length, 11) + name + '\0'), data];
  const parts = files.flatMap((file, i) => entry(file.name, file.data, i + 1, file.mode, 1, file.time));
  return Buffer.concat([...parts, ...entry('TRAILER!!!', Buffer.alloc(0), 0, 0, 1, 0)]);
}

const crcTable = Array.from({ length: 256 }, (_, i) => {
  let crc = i << 24;
  for (let bit = 0; bit < 8; bit++) crc = crc & 0x80000000 ? (crc << 1) ^ 0x04c11db7 : crc << 1;
  return crc;
});

/** The checksum of the POSIX command cksum. */
export function cksum(data) {
  let crc = 0;
  for (const byte of data) crc = (crc << 8) ^ crcTable[((crc >>> 24) ^ byte) & 255];
  for (let length = data.length; length > 0; length = Math.floor(length / 256)) crc = (crc << 8) ^ crcTable[((crc >>> 24) ^ length) & 255];
  return ~crc >>> 0;
}

/** Big-endian fields: struct([4, 1], [2, 3], Buffer) is a 32-bit 1, a 16-bit 3 and the buffer. */
function struct(...fields) {
  return Buffer.concat(fields.map(field => {
    if (Buffer.isBuffer(field)) return field;
    const buffer = Buffer.alloc(field[0]);
    buffer.writeUIntBE(field[1], 0, field[0]);
    return buffer;
  }));
}

/**
 * The bill of materials, which the Installer checks and keeps as the receipt. Apple does not document the format; this
 * is what bomutils (https://github.com/hogliest/bomutils) found out, and its lsbom reads the result.
 */
export function bom(files) {
  const pageSize = 256;
  const blocks = [Buffer.alloc(0)]; // block 0 is always empty
  const add = block => blocks.push(block) - 1;
  const text = value => Buffer.from(value + '\0');
  const tree = (child, blockSize, count) => struct(Buffer.from('tree'), [4, 1], [4, child], [4, blockSize], [4, count], [1, 0]);
  const page = (leaf, entries, forward, backward) =>
    struct([2, leaf ? 1 : 0], [2, entries.length], [4, forward], [4, backward], ...entries.flat().map(value => [4, value]));
  const emptyTree = blockSize => add(tree(add(page(true, [], 0, 0)), blockSize, 0));

  const info = add(struct([4, 1], [4, files.length + 1], [4, 1], [4, 0], [4, 0], [4, 0], [4, 0]));

  // The entries are ordered by the number of their folder and then by name, so number them level by level.
  const depth = file => file.name.split('/').length;
  const parentName = file => file.name.slice(0, file.name.lastIndexOf('/'));
  const numbers = new Map();
  const children = Map.groupBy(files.slice(1), parentName);
  const ordered = [files[0]];
  for (let i = 0; i < ordered.length; i++) {
    numbers.set(ordered[i].name, i + 1);
    ordered.push(...(children.get(ordered[i].name) ?? []));
  }
  const entries = ordered.map((file, i) => {
    const isFile = (file.mode & regular) !== 0;
    const details = add(struct([1, isFile ? 1 : 2], [1, 1], [2, 3], [2, file.mode], [4, rootUser], [4, adminGroup],
      [4, isFile ? file.time : 0], [4, file.data.length], [1, 1], [4, isFile ? cksum(file.data) : 0], [4, 0]));
    const key = add(struct([4, i + 1], [4, details]));
    const name = file.name.slice(file.name.lastIndexOf('/') + 1);
    return [key, add(struct([4, depth(file) === 1 ? 0 : numbers.get(parentName(file))], text(name)))];
  });

  // One page of entries is the whole tree; more of them hang below a page that lists the last entry of each.
  const count = Math.ceil(entries.length / pageSize);
  const first = blocks.length;
  for (let i = 0; i < count; i++) {
    add(page(true, entries.slice(i * pageSize, (i + 1) * pageSize), i + 1 < count ? first + i + 1 : 0, i > 0 ? first + i - 1 : 0));
  }
  const top = count === 1 ? first
    : add(page(false, Array.from({ length: count }, (_, i) => [first + i, entries[Math.min((i + 1) * pageSize, entries.length) - 1][1]]), 0, 0));
  const paths = add(tree(top, 4096, entries.length));
  const hardLinks = emptyTree(4096);
  const versions = add(struct([4, 1], [4, emptyTree(128)], [4, 0], [1, 0]));
  const sizes = emptyTree(4096);

  const variables = [['BomInfo', info], ['Paths', paths], ['HLIndex', hardLinks], ['VIndex', versions], ['Size64', sizes]];
  const directoryOfNames = struct([4, variables.length], ...variables.flatMap(([name, block]) => [[4, block], [1, name.length], Buffer.from(name)]));
  const headerSize = 512;
  let offset = headerSize + directoryOfNames.length;
  const index = struct([4, blocks.length], ...blocks.flatMap(block => {
    const pointer = [[4, block.length === 0 ? 0 : offset], [4, block.length]];
    offset += block.length;
    return pointer;
  }), [4, 0], Buffer.alloc(16)); // no free blocks
  const header = struct(Buffer.from('BOMStore'), [4, 1], [4, blocks.length - 1], [4, offset], [4, index.length], [4, headerSize], [4, directoryOfNames.length]);
  return Buffer.concat([header, Buffer.alloc(headerSize - header.length), directoryOfNames, ...blocks, index]);
}

/** The files of one component, as they go in the archive below its name. */
export function component({ identifier, version, location, payload, scripts }) {
  const files = filesOf(payload);
  const bytes = files.reduce((sum, file) => sum + file.data.length, 0);
  const steps = Object.keys(scripts ?? {}).filter(name => name === 'preinstall' || name === 'postinstall');
  const info = `<?xml version="1.0" encoding="utf-8"?>
<pkg-info overwrite-permissions="true" relocatable="false" identifier="${identifier}" postinstall-action="none" version="${version}" format-version="2" install-location="${location}" auth="root">
    <payload numberOfFiles="${files.length}" installKBytes="${Math.ceil(bytes / 1024)}"/>
${steps.length === 0 ? '' : `    <scripts>\n${steps.map(name => `        <${name} file="./${name}"/>\n`).join('')}    </scripts>\n`}</pkg-info>
`;
  const now = Math.floor(Date.now() / 1000);
  return {
    kilobytes: Math.ceil(bytes / 1024),
    files: {
      Bom: bom(files),
      PackageInfo: Buffer.from(info),
      Payload: gzipSync(cpio(files), { level: 9 }),
      ...(steps.length > 0 && {
        Scripts: gzipSync(cpio([{ name: '.', data: Buffer.alloc(0), mode: directory | 0o755, time: now },
          ...Object.entries(scripts).map(([name, data]) => ({ name: `./${name}`, data: Buffer.from(data), mode: regular | 0o755, time: now }))])),
      }),
    },
  };
}

/** A xar archive of { name: Buffer, or a folder of the same }. */
export function xar(content) {
  const heap = [];
  const checksumSize = 20;
  let offset = checksumSize; // the table of contents' own checksum comes first
  let id = 0;
  const sha1 = data => createHash('sha1').update(data).digest();
  const describe = (entries, indent) => Object.entries(entries).map(([name, value]) => {
    const isFile = Buffer.isBuffer(value);
    const open = `${indent}<file id="${++id}">\n${indent} <name>${name}</name>\n${indent} <type>${isFile ? 'file' : 'directory'}</type>\n`;
    if (!isFile) return `${open}${indent} <mode>0755</mode>\n${describe(value, indent + ' ')}${indent}</file>\n`;
    const sum = sha1(value).toString('hex');
    const text = `${open}${indent} <mode>0644</mode>\n${indent} <data>\n${indent}  <archived-checksum style="sha1">${sum}</archived-checksum>\n`
      + `${indent}  <extracted-checksum style="sha1">${sum}</extracted-checksum>\n${indent}  <encoding style="application/octet-stream"/>\n`
      + `${indent}  <size>${value.length}</size>\n${indent}  <offset>${offset}</offset>\n${indent}  <length>${value.length}</length>\n${indent} </data>\n${indent}</file>\n`;
    heap.push(value);
    offset += value.length;
    return text;
  }).join('');
  const files = describe(content, '  ');
  const contents = Buffer.from(`<?xml version="1.0" encoding="UTF-8"?>
<xar>
 <toc>
  <creation-time>${new Date().toISOString().slice(0, 19)}</creation-time>
  <checksum style="sha1">
   <size>${checksumSize}</size>
   <offset>0</offset>
  </checksum>
${files} </toc>
</xar>
`);
  const compressed = deflateSync(contents, { level: 9 });
  const header = Buffer.alloc(28);
  header.write('xar!');
  header.writeUInt16BE(header.length, 4);
  header.writeUInt16BE(1, 6); // version
  header.writeBigUInt64BE(BigInt(compressed.length), 8);
  header.writeBigUInt64BE(BigInt(contents.length), 16);
  header.writeUInt32BE(1, 24); // the checksums are SHA-1
  return Buffer.concat([header, compressed, sha1(compressed), ...heap]);
}
