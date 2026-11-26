use flate2::bufread::DeflateDecoder;
use serde::Serialize;
use sha2::{Digest, Sha256};
use std::{
    collections::HashSet,
    env,
    fs::{File, OpenOptions},
    io::{self, BufRead, BufReader, BufWriter, Read, Seek, SeekFrom, Write},
    path::Path,
    process::ExitCode,
};

const VERSION: i32 = 2_005_001;
const MIB: u64 = 1024 * 1024;
const INFLATED_LIMIT: u64 = 1024 * MIB;
const SCRATCH: usize = 64 * 1024;
const STRESS: [&str; 6] = ["S11", "S22", "S33", "S12", "S23", "S13"];
const DISPLACEMENT: [&str; 3] = ["U1", "U2", "U3"];

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct Record {
    name: String,
    step: i32,
    increment: i32,
    time_bits: u32,
    components: Vec<String>,
    offset: u64,
    bytes: u64,
    values: usize,
    projectable: bool,
}

struct Surface {
    step: i32,
    increment: i32,
    time_bits: u32,
    required: usize,
    nodes: Vec<(i32, usize)>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct Report {
    catalog: Vec<Record>,
    nodes: usize,
    surface_sha256: String,
}

fn invalid(reason: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, reason)
}

fn word(r: &mut impl Read) -> io::Result<u32> {
    let mut bytes = [0; 4];
    r.read_exact(&mut bytes)?;
    Ok(u32::from_le_bytes(bytes))
}

fn count(r: &mut impl Read, maximum: usize) -> io::Result<usize> {
    let value = word(r)? as usize;
    if value > maximum {
        return Err(invalid("Count exceeds the supported range."));
    }
    Ok(value)
}

fn byte(r: &mut impl Read) -> io::Result<u8> {
    let mut bytes = [0];
    r.read_exact(&mut bytes)?;
    Ok(bytes[0])
}

fn name(r: &mut impl Read, length: usize) -> io::Result<String> {
    let mut bytes = vec![0; length];
    r.read_exact(&mut bytes)?;
    String::from_utf8(bytes).map_err(|_| invalid("Invalid UTF-8 name."))
}

fn field_name(r: &mut impl Read) -> io::Result<String> {
    // The version-pinned field strings use BinaryWriter's 7-bit length.
    let mut length = 0;
    for shift in (0..=7).step_by(7) {
        let next = byte(r)?;
        length |= usize::from(next & 127) << shift;
        if next < 128 && length <= 4096 {
            return name(r, length);
        }
    }
    Err(invalid("Field name exceeds the limit."))
}

fn optional_name(r: &mut impl Read) -> io::Result<()> {
    match word(r)? {
        0 => Ok(()),
        1 => field_name(r).map(drop),
        _ => Err(invalid("Invalid field metadata flag.")),
    }
}

fn read_surface(path: &Path) -> io::Result<Surface> {
    let file = File::open(path)?;
    let length = file.metadata()?.len();
    let mut r = BufReader::new(file);
    let mut magic = [0; 8];
    r.read_exact(&mut magic)?;
    let step = word(&mut r)? as i32;
    let increment = word(&mut r)? as i32;
    let time_bits = word(&mut r)?;
    let required = count(&mut r, 10_000_000)?;
    let size = count(&mut r, 10_000_000)?;
    if &magic != b"PMXPIL1\0"
        || step < 1
        || increment < 1
        || required == 0
        || size == 0
        || length != 28 + 8 * size as u64
    {
        return Err(invalid("Invalid surface map."));
    }
    let mut nodes = Vec::with_capacity(size);
    let mut previous = 0;
    for _ in 0..size {
        let id = word(&mut r)? as i32;
        let offset = count(&mut r, required - 1)?;
        if id < 1 || offset < previous {
            return Err(invalid("Invalid surface map entry."));
        }
        nodes.push((id, offset));
        previous = offset;
    }
    Ok(Surface {
        step,
        increment,
        time_bits,
        required,
        nodes,
    })
}

fn block_length(r: &mut (impl Read + Seek), length: u64) -> io::Result<u64> {
    let bytes = count(r, 512 * MIB as usize)? as u64;
    if bytes == 0 || bytes > length.saturating_sub(r.stream_position()?) {
        return Err(invalid("Invalid compressed block length."));
    }
    Ok(bytes)
}

fn read_prefix(r: &mut (impl Read + Seek), length: u64) -> io::Result<usize> {
    let mut magic = [0; 8];
    r.read_exact(&mut magic)?;
    if &magic != b"PMXRSLT1" || word(r)? != 1 || word(r)? as i32 != VERSION || word(r)? != 1 {
        return Err(invalid("Expected a version 2.5.1 result envelope."));
    }
    let label_len = count(r, 4096)?;
    let label = name(r, label_len)?;
    let mut bytes = [0; 8];
    r.read_exact(&mut bytes)?;
    let binary_bytes = u64::from_le_bytes(bytes);
    if label.trim().is_empty()
        || binary_bytes > 768 * MIB
        || binary_bytes != length - r.stream_position()?
        || word(r)? != 1
    {
        return Err(invalid("Invalid result collection."));
    }
    let set_len = count(r, 4096)?;
    if !name(r, set_len)?.eq_ignore_ascii_case(&label) || word(r)? != 1 {
        return Err(invalid("Invalid result set."));
    }
    let mesh_bytes = block_length(r, length)?;
    r.seek(SeekFrom::Current(mesh_bytes as i64))?;
    match word(r)? as i32 {
        -1 => Ok(0),
        1 => count(r, 100_000),
        _ => Err(invalid("Invalid field collection state.")),
    }
}

type ComponentValues = Vec<Vec<f32>>;

fn read_record(
    input: &mut (impl BufRead + Seek),
    length: u64,
    scratch: &mut [u8],
    surface: Option<&Surface>,
    expected: &[&str],
) -> io::Result<(Record, ComponentValues)> {
    let offset = input.stream_position()?;
    let compressed = block_length(input, length)?;
    let mut r = DeflateDecoder::new((&mut *input).take(compressed)).take(INFLATED_LIMIT + 1);
    if word(&mut r)? != 1 {
        return Err(invalid("Missing field metadata."));
    }
    let label = field_name(&mut r)?;
    optional_name(&mut r)?;
    word(&mut r)?; // global increment
    word(&mut r)?; // method
    if word(&mut r)? != 1 {
        return Err(invalid("Expected a static result field."));
    }
    let time_bits = word(&mut r)?;
    let step = word(&mut r)? as i32;
    let increment = word(&mut r)? as i32;
    optional_name(&mut r)?;
    r.read_exact(&mut [0; 4])?; // display flags
    if step < 1 || increment < 1 || word(&mut r)? != 1 || field_name(&mut r)? != label {
        return Err(invalid("Missing or inconsistent field."));
    }
    let component_count = match word(&mut r)? {
        0 => 0,
        1 => count(&mut r, 1024)?,
        _ => return Err(invalid("Invalid component collection state.")),
    };
    if surface.is_some() && component_count != expected.len() {
        return Err(invalid("Unexpected projected component count."));
    }
    let mut components = Vec::with_capacity(component_count);
    let mut projected = Vec::new();
    let mut values = 0;
    let mut projectable = true;
    for number in 0..component_count {
        let component = field_name(&mut r)?;
        if expected.get(number).is_some_and(|name| component != *name) {
            return Err(invalid("Unexpected projected component order."));
        }
        if components.contains(&component) {
            return Err(invalid("Duplicate field component."));
        }
        components.push(component);
        byte(&mut r)?; // invariant flag
        let size = count(&mut r, 100_000_000)?;
        if number > 0 && values != size {
            return Err(invalid("Inconsistent component value count."));
        }
        values = size;
        let mut start = 0;
        let mut extracted = Vec::new();
        if let Some(surface) = surface {
            if size < surface.required {
                return Err(invalid("Missing surface values."));
            }
            extracted.reserve_exact(surface.nodes.len());
        }
        while start < size {
            let end = (start + scratch.len() / 4).min(size);
            let block = &mut scratch[..4 * (end - start)];
            r.read_exact(block)?;
            if let Some(surface) = surface {
                for &(_, index) in &surface.nodes[extracted.len()..] {
                    if index >= end {
                        break;
                    }
                    let at = (index - start) * 4;
                    extracted.push(f32::from_le_bytes(block[at..at + 4].try_into().unwrap()));
                }
            } else if projectable {
                projectable = block
                    .as_chunks::<4>()
                    .0
                    .iter()
                    .all(|bytes| u32::from_le_bytes(*bytes) & 0x7fff_ffff <= 1e15f32.to_bits());
            }
            start = end;
        }
        if surface.is_some() {
            projected.push(extracted);
        }
    }
    if byte(&mut r)? != 0 || word(&mut r)? != 0 {
        return Err(invalid("Expected a real field with finalized values."));
    }
    r.read_exact(&mut [0; 4])?;
    if r.read(&mut [0])? != 0 || r.limit() == 0 {
        return Err(invalid("Unexpected trailing field data."));
    }
    input.seek(SeekFrom::Start(offset + 4 + compressed))?;
    Ok((
        Record {
            name: label,
            step,
            increment,
            time_bits,
            components,
            offset,
            bytes: compressed + 4,
            values,
            projectable,
        },
        projected,
    ))
}

fn run(path: &Path) -> io::Result<Report> {
    let surface = read_surface(&path.join("surface.bin"))?;
    let file = File::open(path.join("results.bin"))?;
    let length = file.metadata()?.len();
    if !(32..=772 * MIB).contains(&length) {
        return Err(invalid("Invalid result payload size."));
    }
    let mut input = BufReader::with_capacity(SCRATCH, file);
    let records = read_prefix(&mut input, length)?;
    let mut scratch = vec![0; SCRATCH];
    let mut catalog = Vec::with_capacity(records);
    let mut keys = HashSet::new();
    let mut catalog_budget = 128 * MIB;
    for _ in 0..records {
        let (record, _) = read_record(&mut input, length, &mut scratch, None, &[])?;
        let bytes = 128
            + record
                .components
                .iter()
                .map(|c| 128 + 2 * (c.len() + record.name.len()))
                .sum::<usize>();
        catalog_budget = catalog_budget
            .checked_sub(bytes as u64)
            .ok_or_else(|| invalid("Result catalog exceeds the limit."))?;
        if !keys.insert((record.name.to_uppercase(), record.step, record.increment)) {
            return Err(invalid("Duplicate result field."));
        }
        catalog.push(record);
    }
    let mut select = |name, order: &[&str]| {
        let r = catalog
            .iter()
            .find(|r| {
                r.name == name
                    && r.step == surface.step
                    && r.increment == surface.increment
                    && r.time_bits == surface.time_bits
                    && r.projectable
                    && r.values >= surface.required
                    && r.components == order
            })
            .ok_or_else(|| {
                invalid("Missing projectable pilot field or unexpected component order.")
            })?;
        input.seek(SeekFrom::Start(r.offset))?;
        read_record(&mut input, length, &mut scratch, Some(&surface), order)
            .map(|(_, values)| values)
    };
    let stress = select("STRESS", &STRESS)?;
    let vector = select("DISP", &DISPLACEMENT)?;
    let mut hash = Sha256::new();
    let mut rows = Vec::with_capacity(20 * 4096);
    for (i, (id, _)) in surface.nodes.iter().enumerate() {
        append_row(&mut rows, *id, i, &stress, Some(&vector));
        if rows.len() == 20 * 4096 {
            hash.update(&rows);
            rows.clear();
        }
    }
    hash.update(&rows);
    Ok(Report {
        catalog,
        nodes: surface.nodes.len(),
        surface_sha256: format!("{:x}", hash.finalize()),
    })
}

fn append_row(
    rows: &mut Vec<u8>,
    id: i32,
    i: usize,
    stress: &ComponentValues,
    vector: Option<&ComponentValues>,
) {
    let a = stress[0][i] - stress[1][i];
    let b = stress[1][i] - stress[2][i];
    let c = stress[2][i] - stress[0][i];
    let (x, y, z) = (stress[3][i], stress[4][i], stress[5][i]);
    let mises =
        f64::from(0.5 * (a * a + b * b + c * c + 6.0 * (x * x + y * y + z * z))).sqrt() as f32;
    rows.extend(id.to_le_bytes());
    rows.extend(mises.to_le_bytes());
    if let Some(vector) = vector {
        for values in vector {
            rows.extend(values[i].to_le_bytes());
        }
    }
}

fn project(payload: &Path, map: &Path, output: &Path, offsets: (u64, u64)) -> io::Result<()> {
    let surface = read_surface(map)?;
    let file = File::open(payload)?;
    let length = file.metadata()?.len();
    if !(32..=772 * MIB).contains(&length) {
        return Err(invalid("Invalid result payload size."));
    }
    let mut input = BufReader::with_capacity(SCRATCH, file);
    read_prefix(&mut input, length)?;
    let first_field = input.stream_position()?;
    let mut scratch = vec![0; SCRATCH];
    let mut select = |offset, name: &str, order: &[&str]| {
        if offset < first_field || offset >= length {
            return Err(invalid("Invalid selected record offset."));
        }
        input.seek(SeekFrom::Start(offset))?;
        let (record, values) =
            read_record(&mut input, length, &mut scratch, Some(&surface), order)?;
        if record.name != name
            || record.step != surface.step
            || record.increment != surface.increment
            || record.time_bits != surface.time_bits
        {
            return Err(invalid(
                "Selected record does not match the requested field and frame.",
            ));
        }
        Ok(values)
    };
    let stress = select(offsets.0, "STRESS", &STRESS)?;
    let vector = (offsets.1 != 0)
        .then(|| select(offsets.1, "DISP", &DISPLACEMENT))
        .transpose()?;
    let mut writer = BufWriter::with_capacity(
        SCRATCH,
        OpenOptions::new()
            .create_new(true)
            .write(true)
            .open(output)?,
    );
    writer.write_all(b"PMXVAL1\0")?;
    writer.write_all(&(surface.nodes.len() as u32).to_le_bytes())?;
    let row_bytes = if vector.is_some() { 20 } else { 8 };
    let mut rows = Vec::with_capacity(row_bytes * 4096);
    for (i, (id, _)) in surface.nodes.iter().enumerate() {
        append_row(&mut rows, *id, i, &stress, vector.as_ref());
        if rows.len() == row_bytes * 4096 {
            writer.write_all(&rows)?;
            rows.clear();
        }
    }
    writer.write_all(&rows)?;
    writer.flush()
}

fn offset(value: &std::ffi::OsStr) -> io::Result<u64> {
    value
        .to_str()
        .and_then(|s| s.parse().ok())
        .ok_or_else(|| invalid("Invalid record offset."))
}

fn main() -> ExitCode {
    let args: Vec<_> = env::args_os().skip(1).collect();
    let result = match args.as_slice() {
        [directory] => run(Path::new(directory)).map(|report| {
            println!(
                "{}",
                serde_json::to_string(&report).expect("serializable pilot report")
            );
        }),
        [mode, payload, map, output, stress, vector] if mode == "--project" => offset(stress)
            .and_then(|s| {
                offset(vector).and_then(|v| {
                    project(
                        Path::new(payload),
                        Path::new(map),
                        Path::new(output),
                        (s, v),
                    )
                })
            }),
        _ => Err(invalid(
            "Usage: prepomax-result-worker STAGED_DIRECTORY or --project PAYLOAD MAP OUTPUT STRESS_OFFSET DISP_OFFSET",
        )),
    };
    match result {
        Ok(()) => ExitCode::SUCCESS,
        Err(error) => {
            eprintln!("{error}");
            ExitCode::FAILURE
        }
    }
}
