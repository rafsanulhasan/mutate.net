//! Converts byte offsets to 1-based lines and columns, and to UTF-16 offsets (what .NET counts).

pub struct LineIndex<'s> {
    source: &'s str,
    starts: Vec<u32>,
    /// The UTF-16 offset of each line start.
    starts_utf16: Vec<u32>,
}

impl<'s> LineIndex<'s> {
    pub fn new(source: &'s str) -> Self {
        let mut starts = vec![0];
        let bytes = source.as_bytes();
        let mut i = 0;
        while i < bytes.len() {
            match bytes[i] {
                b'\r' if bytes.get(i + 1) == Some(&b'\n') => {
                    starts.push(i as u32 + 2);
                    i += 1;
                }
                b'\n' | b'\r' => starts.push(i as u32 + 1),
                _ => {}
            }

            i += 1;
        }

        let mut starts_utf16 = Vec::with_capacity(starts.len());
        let mut total = 0;
        let mut previous = 0;
        for &start in &starts {
            total += utf16_len(&source[previous as usize..start as usize]);
            starts_utf16.push(total);
            previous = start;
        }

        Self {
            source,
            starts,
            starts_utf16,
        }
    }

    pub fn line_of(&self, offset: u32) -> u32 {
        match self.starts.binary_search(&offset) {
            Ok(i) => i as u32 + 1,
            Err(i) => i as u32,
        }
    }

    /// 1-based line and 1-based column in UTF-16 code units.
    pub fn position(&self, offset: u32) -> (u32, u32) {
        let line = self.line_of(offset);
        let start = self.starts[line as usize - 1];
        (
            line,
            utf16_len(&self.source[start as usize..offset as usize]) + 1,
        )
    }

    pub fn utf16_offset(&self, offset: u32) -> u32 {
        let line = self.line_of(offset) as usize - 1;
        self.starts_utf16[line]
            + utf16_len(&self.source[self.starts[line] as usize..offset as usize])
    }
}

fn utf16_len(text: &str) -> u32 {
    text.chars().map(|c| c.len_utf16() as u32).sum()
}
