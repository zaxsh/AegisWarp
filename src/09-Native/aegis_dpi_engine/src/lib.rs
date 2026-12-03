use std::slice;

#[no_mangle]
pub extern "C" fn aegis_dpi_engine_version() -> u32 {
    1
}

/// Locates the TLS ClientHello SNI hostname byte offset and length inside a TLS record.
/// Returns 0 on success, -1 if input is not a TLS ClientHello or has no SNI extension.
#[no_mangle]
pub unsafe extern "C" fn aegis_dpi_find_tls_sni(
    data: *const u8,
    len: usize,
    sni_offset_out: *mut usize,
    sni_len_out: *mut usize,
) -> i32 {
    if data.is_null() || sni_offset_out.is_null() || sni_len_out.is_null() {
        return -1;
    }

    let bytes = slice::from_raw_parts(data, len);
    match find_tls_sni(bytes) {
        Some((offset, sni_len)) => {
            *sni_offset_out = offset;
            *sni_len_out = sni_len;
            0
        }
        None => -1,
    }
}

/// Computes the byte index inside a TLS ClientHello where segment 1 should end so that the SNI
/// extension is split across two TCP segments.
#[no_mangle]
pub unsafe extern "C" fn aegis_dpi_plan_tls_split(
    data: *const u8,
    len: usize,
    split_pos: usize,
    first_chunk_len_out: *mut usize,
) -> i32 {
    if data.is_null() || first_chunk_len_out.is_null() {
        return -1;
    }

    let bytes = slice::from_raw_parts(data, len);
    if let Some((sni_off, sni_len)) = find_tls_sni(bytes) {
        let delta = if split_pos == 0 { 1 } else { split_pos.min(sni_len.saturating_sub(1).max(1)) };
        let boundary = (sni_off + delta).min(len);
        *first_chunk_len_out = boundary;
        return 0;
    }

    if len > 2 {
        *first_chunk_len_out = (len / 2).max(1);
        0
    } else {
        -1
    }
}

/// Applies HTTP `Host:` header case/spacing desync without altering HTTP semantics.
#[no_mangle]
pub unsafe extern "C" fn aegis_dpi_desync_http_host(
    input: *const u8,
    input_len: usize,
    output: *mut u8,
    output_cap: usize,
    output_len_out: *mut usize,
) -> i32 {
    if input.is_null() || output.is_null() || output_len_out.is_null() {
        return -1;
    }

    let src = slice::from_raw_parts(input, input_len);
    let transformed = desync_http_host(src);
    if transformed.len() > output_cap {
        return -2;
    }

    let dst = slice::from_raw_parts_mut(output, output_cap);
    dst[..transformed.len()].copy_from_slice(&transformed);
    *output_len_out = transformed.len();
    0
}

/// Checks if a UDP payload looks like a QUIC Initial packet and pads/obfuscates trailing bytes up to 1280 B.
#[no_mangle]
pub unsafe extern "C" fn aegis_dpi_obfuscate_quic_initial(
    input: *const u8,
    input_len: usize,
    output: *mut u8,
    output_cap: usize,
    output_len_out: *mut usize,
) -> i32 {
    if input.is_null() || output.is_null() || output_len_out.is_null() {
        return -1;
    }

    let src = slice::from_raw_parts(input, input_len);
    if src.len() < 12 || (src[0] & 0x80) == 0 {
        return -1;
    }

    let target_len = src.len().max(1200).min(output_cap);
    if target_len < src.len() {
        return -2;
    }

    let dst = slice::from_raw_parts_mut(output, output_cap);
    dst[..src.len()].copy_from_slice(src);
    for b in &mut dst[src.len()..target_len] {
        *b = 0;
    }
    *output_len_out = target_len;
    0
}

pub fn find_tls_sni(data: &[u8]) -> Option<(usize, usize)> {
    if data.len() < 43 || data[0] != 0x16 || data[5] != 0x01 {
        return None;
    }

    let mut pos = 5 + 4 + 2 + 32; // record(5) + handshake(4) + legacy_ver(2) + random(32)
    if pos >= data.len() {
        return None;
    }

    let sid_len = data[pos] as usize;
    pos += 1 + sid_len;
    if pos + 2 > data.len() {
        return None;
    }

    let cs_len = u16::from_be_bytes([data[pos], data[pos + 1]]) as usize;
    pos += 2 + cs_len;
    if pos + 1 > data.len() {
        return None;
    }

    let comp_len = data[pos] as usize;
    pos += 1 + comp_len;
    if pos + 2 > data.len() {
        return None;
    }

    let ext_total = u16::from_be_bytes([data[pos], data[pos + 1]]) as usize;
    pos += 2;
    let ext_end = (pos + ext_total).min(data.len());

    while pos + 4 <= ext_end {
        let ext_type = u16::from_be_bytes([data[pos], data[pos + 1]]);
        let ext_len = u16::from_be_bytes([data[pos + 2], data[pos + 3]]) as usize;
        pos += 4;
        if pos + ext_len > ext_end {
            break;
        }

        if ext_type == 0x0000 && ext_len >= 5 {
            let mut sni_pos = pos + 2; // skip ServerNameList length
            while sni_pos + 3 <= pos + ext_len {
                let name_type = data[sni_pos];
                let name_len = u16::from_be_bytes([data[sni_pos + 1], data[sni_pos + 2]]) as usize;
                sni_pos += 3;
                if name_type == 0x00 && sni_pos + name_len <= pos + ext_len {
                    return Some((sni_pos, name_len));
                }
                sni_pos += name_len;
            }
        }

        pos += ext_len;
    }

    None
}

pub fn desync_http_host(src: &[u8]) -> Vec<u8> {
    const NEEDLE: &[u8] = b"\r\nHost: ";
    if let Some(idx) = src.windows(NEEDLE.len()).position(|w| w.eq_ignore_ascii_case(NEEDLE)) {
        let mut out = Vec::with_capacity(src.len() + 1);
        out.extend_from_slice(&src[..idx]);
        out.extend_from_slice(b"\r\nhOsT:  ");
        out.extend_from_slice(&src[idx + NEEDLE.len()..]);
        return out;
    }

    src.to_vec()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn build_sample_client_hello(host: &str) -> Vec<u8> {
        let host_bytes = host.as_bytes();
        let sni_entry_len = 1 + 2 + host_bytes.len();
        let sni_ext_len = 2 + sni_entry_len;
        let ext_total = 4 + sni_ext_len;
        let hs_body_len = 2 + 32 + 1 + 2 + 2 + 1 + 1 + 2 + ext_total;
        let rec_len = 4 + hs_body_len;

        let mut buf = Vec::with_capacity(5 + rec_len);
        buf.extend_from_slice(&[0x16, 0x03, 0x01]);
        buf.extend_from_slice(&(rec_len as u16).to_be_bytes());
        buf.push(0x01);
        buf.push(((hs_body_len >> 16) & 0xff) as u8);
        buf.extend_from_slice(&(hs_body_len as u16).to_be_bytes());
        buf.extend_from_slice(&[0x03, 0x03]);
        buf.extend_from_slice(&[0xAA; 32]);
        buf.push(0); // session id len
        buf.extend_from_slice(&2u16.to_be_bytes());
        buf.extend_from_slice(&[0x13, 0x01]);
        buf.push(1);
        buf.push(0);
        buf.extend_from_slice(&(ext_total as u16).to_be_bytes());
        buf.extend_from_slice(&0u16.to_be_bytes());
        buf.extend_from_slice(&(sni_ext_len as u16).to_be_bytes());
        buf.extend_from_slice(&(sni_entry_len as u16).to_be_bytes());
        buf.push(0x00);
        buf.extend_from_slice(&(host_bytes.len() as u16).to_be_bytes());
        buf.extend_from_slice(host_bytes);
        buf
    }

    #[test]
    fn finds_sni_and_splits_inside_hostname() {
        let hello = build_sample_client_hello("blocked.example.org");
        let (off, len) = find_tls_sni(&hello).expect("sni");
        assert_eq!(&hello[off..off + len], b"blocked.example.org");

        let mut split = 0usize;
        let rc = unsafe { aegis_dpi_plan_tls_split(hello.as_ptr(), hello.len(), 3, &mut split) };
        assert_eq!(rc, 0);
        assert!(split > off && split < off + len);
    }

    #[test]
    fn desyncs_http_host_header() {
        let req = b"GET / HTTP/1.1\r\nHost: example.com\r\n\r\n";
        let out = desync_http_host(req);
        assert!(out.windows(7).any(|w| w == b"hOsT:  "));
    }

    #[test]
    fn obfuscates_quic_initial_to_1200_bytes() {
        let mut quic = vec![0xC3; 64];
        let mut out = vec![0u8; 1300];
        let mut out_len = 0usize;
        let rc = unsafe {
            aegis_dpi_obfuscate_quic_initial(quic.as_ptr(), quic.len(), out.as_mut_ptr(), out.len(), &mut out_len)
        };
        assert_eq!(rc, 0);
        assert_eq!(out_len, 1200);
        quic.clear();
    }
}
