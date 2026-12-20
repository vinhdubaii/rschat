//! Headless stand-in for `eframe`.
//!
//! Upstream core code (call, media, worker, ...) only needs `eframe::egui::{Context, ColorImage, ..}`
//! as plain data/wake-up types. Re-exporting the real `egui` crate keeps those paths compiling
//! unchanged, while the window/GL stack (winit, glow, ...) is never built.

pub use egui;
