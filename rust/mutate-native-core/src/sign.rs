//! The signature of a program for macOS. Apple's Arm64 processors run no page of code that differs from the hash the
//! program's signature has for it. The signature that linkers make holds nothing but these hashes, so a changed program
//! gets the hashes of its changed pages.

use anyhow::{Context, Result, bail};
use object::LittleEndian;
use object::macho::{CPU_TYPE_ARM64, MachHeader64};
use object::read::macho::MachHeader;
use sha2::{Digest, Sha256};

const EMBEDDED_SIGNATURE: u32 = 0xFADE_0CC0;
const CODE_DIRECTORY: u32 = 0xFADE_0C02;
/// Where a signature has the certificate of who signed it.
const CERTIFICATE: u32 = 0x1_0000;

/// The list of hashes in a signature.
struct Directory {
    /// Where the hash of the first page is in the file.
    hashes: usize,
    pages: usize,
    page_size: usize,
    /// How much of the file has hashes.
    limit: usize,
}

fn number(bytes: &[u8], at: usize) -> Result<u32> {
    Ok(u32::from_be_bytes(*bytes.get(at..).and_then(|b| b.first_chunk()).context("its signature is cut off")?))
}

/// The list of hashes, if the program is signed: Intel processors also run it without.
fn directory(program: &[u8]) -> Result<Option<Directory>> {
    let header = MachHeader64::<LittleEndian>::parse(program, 0)?;
    let mut commands = header.load_commands(LittleEndian, program, 0)?;
    let mut at = None;
    while let Some(command) = commands.next()? {
        if command.cmd() == object::macho::LC_CODE_SIGNATURE {
            at = Some(command.data::<object::macho::LinkeditDataCommand<LittleEndian>>()?.dataoff.get(LittleEndian) as usize);
        }
    }

    let Some(at) = at else {
        if header.cputype(LittleEndian) == CPU_TYPE_ARM64 {
            bail!("it is not signed, so macOS does not run it: sign it with codesign --sign - <program>");
        }

        return Ok(None);
    };
    if number(program, at)? != EMBEDDED_SIGNATURE {
        bail!("its signature is of an unknown kind");
    }

    let mut found = None;
    for i in 0..number(program, at + 8)? as usize {
        let kind = number(program, at + 12 + i * 8)?;
        let blob = at + number(program, at + 16 + i * 8)? as usize;
        if kind == CERTIFICATE && number(program, blob + 4)? > 8 {
            bail!("it is signed with a certificate, which allows no change: sign it with codesign --force --sign - <program>");
        }

        if number(program, blob)? != CODE_DIRECTORY {
            continue;
        }

        let sizes = number(program, blob + 36)?.to_be_bytes(); // of a hash, its kind, the platform and the page
        if found.is_some() || sizes[..2] != [32, 2] {
            bail!("its signature has other hashes than SHA-256: sign it with codesign --force --sign - <program>");
        }

        found = Some(Directory {
            hashes: blob + number(program, blob + 16)? as usize,
            pages: number(program, blob + 28)? as usize,
            limit: number(program, blob + 32)? as usize,
            page_size: 1 << sizes[3].min(31),
        });
    }

    found.context("its signature has no hashes").map(Some)
}

/// Corrects the hashes of the pages that hold the changed places.
pub fn correct(program: &mut [u8], changed: impl Iterator<Item = usize>) -> Result<()> {
    let Some(directory) = directory(program)? else { return Ok(()) };
    let mut pages: Vec<usize> = changed.map(|at| at / directory.page_size).collect();
    pages.sort_unstable();
    pages.dedup();
    for page in pages {
        let end = ((page + 1) * directory.page_size).min(directory.limit);
        let contents = program.get(page * directory.page_size..end).filter(|_| page < directory.pages);
        let hash = Sha256::digest(contents.context("its signature does not cover all of its code")?);
        let at = directory.hashes + page * hash.len();
        program.get_mut(at..at + hash.len()).context("its signature is cut off")?.copy_from_slice(&hash);
    }

    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn wrong(program: &[u8]) -> Vec<usize> {
        let directory = directory(program).unwrap().unwrap();
        assert_eq!(directory.pages, directory.limit.div_ceil(directory.page_size));
        (0..directory.pages)
            .filter(|page| {
                let end = ((page + 1) * directory.page_size).min(directory.limit);
                let at = directory.hashes + page * 32;
                program[at..at + 32] != Sha256::digest(&program[page * directory.page_size..end])[..]
            })
            .collect()
    }

    #[test]
    fn a_changed_program_gets_the_hashes_of_its_changed_pages() {
        let mut program = std::fs::read(concat!(env!("CARGO_MANIFEST_DIR"), "/tests/programs/macos-arm64")).unwrap();
        assert!(wrong(&program).is_empty());

        let size = directory(&program).unwrap().unwrap().page_size;
        program[size + 7] ^= 1;
        program[0x430] ^= 1;
        assert_eq!(wrong(&program), [0, 1]);
        correct(&mut program, [size + 7, 0x430, 0x431].into_iter()).unwrap();
        assert!(wrong(&program).is_empty());
    }

    #[test]
    fn a_program_that_cannot_be_signed_again_says_why() {
        let mut program = std::fs::read(concat!(env!("CARGO_MANIFEST_DIR"), "/tests/programs/macos-arm64")).unwrap();
        let limit = directory(&program).unwrap().unwrap().limit;
        assert_eq!(number(&program, limit).unwrap(), EMBEDDED_SIGNATURE);
        // The hashes become a certificate.
        program[limit + 12..limit + 16].copy_from_slice(&CERTIFICATE.to_be_bytes());
        let error = correct(&mut program, [0].into_iter()).unwrap_err().to_string();
        assert!(error.contains("signed with a certificate"), "{error}");
    }
}
