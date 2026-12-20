//! Reads command lines from stdin and reports how the host parser sees each one.
use hostproto_tests::proto::*;
use std::io::BufRead;

fn main() {
    for line in std::io::stdin().lock().lines() {
        let line = line.unwrap_or_default();
        match parse_client_line(line.as_bytes()) {
            Ok(m) => println!("OK   {m:?}"),
            Err(e) => println!("FAIL {} <- {line}", e.code()),
        }
    }
}
