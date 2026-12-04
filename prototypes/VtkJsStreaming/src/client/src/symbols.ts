import type { ActionTreeNode } from './treeActions';

export type SymbolId =
  | 'model'
  | 'geometry'
  | 'mesh'
  | 'part'
  | 'node-set'
  | 'element-set'
  | 'surface'
  | 'feature'
  | 'reference-point'
  | 'cylinder'
  | 'coordinate-system'
  | 'material'
  | 'section'
  | 'constraint'
  | 'contact'
  | 'interaction'
  | 'contact-pair'
  | 'distribution'
  | 'amplitude'
  | 'initial-condition'
  | 'steps'
  | 'step'
  | 'history-output'
  | 'field-output'
  | 'boundary'
  | 'support-fixed'
  | 'load'
  | 'defined-field'
  | 'analysis'
  | 'results'
  | 'export'
  | 'upload'
  | 'project'
  | 'edit'
  | 'rename'
  | 'duplicate'
  | 'toggle'
  | 'copy-conditions'
  | 'remove'
  | 'mesh-append'
  | 'mesh-transform'
  | 'mesh-quality'
  | 'visibility-on'
  | 'visibility-off'
  | 'projection'
  | 'box-zoom'
  | 'cad-split'
  | 'cad-repair'
  | 'cad-export'
  | 'mesher'
  | 'thermal'
  | 'frequency'
  | 'solver-run';

export type SymbolTone = 'slate' | 'blue' | 'red' | 'teal' | 'violet';

// Mustelem-inspired engineering iconography tuned for the light slate & royal-blue workspace UI.
// Strictly geometric SVG primitives (no <text> or <title> elements) so icons contribute zero characters
// to textContent and remain crisp at every DPI under strict CSP.
const SYMBOL_MARKUP: Record<SymbolId, string> = {
  model: [
    '<polygon points="10,2.4 17,6.2 10,10 3,6.2" fill="#edf2ff" stroke="#344b66" stroke-width="1.35" stroke-linejoin="round"/>',
    '<polygon points="3,6.2 10,10 10,17.6 3,13.8" fill="#d7e2f2" stroke="#344b66" stroke-width="1.35" stroke-linejoin="round"/>',
    '<polygon points="17,6.2 10,10 10,17.6 17,13.8" fill="#bdd0ea" stroke="#344b66" stroke-width="1.35" stroke-linejoin="round"/>',
  ].join(''),

  geometry: [
    '<path d="M3 4.5h5v6.5h6.5v5.5H3Z" fill="#dce5f2" stroke="#3c526b" stroke-width="1.4" stroke-linejoin="round"/>',
    '<rect x="12" y="3" width="5" height="5" rx="0.6" fill="#edf2ff" stroke="#3c526b" stroke-width="1.35"/>',
  ].join(''),

  mesh: [
    '<rect x="3" y="4" width="5.5" height="6" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<rect x="3" y="10" width="5.5" height="6" fill="#cfdcef" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<rect x="8.5" y="10" width="6" height="6" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<rect x="12" y="3" width="5" height="5" fill="#edf2ff" stroke="#2455d4" stroke-width="1.35" stroke-linejoin="round"/>',
  ].join(''),

  part: [
    '<rect x="3.5" y="3.5" width="6.2" height="6.5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.4" stroke-linejoin="round"/>',
    '<rect x="3.5" y="10" width="6.2" height="6.5" fill="#cfdcef" stroke="#3c526b" stroke-width="1.4" stroke-linejoin="round"/>',
    '<rect x="9.7" y="10" width="6.8" height="6.5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.4" stroke-linejoin="round"/>',
  ].join(''),

  'node-set': [
    '<rect x="5" y="5" width="10" height="10" fill="#e2ebf6" stroke="#4b617a" stroke-width="1.4" stroke-linejoin="round"/>',
    '<circle cx="5" cy="5" r="2.3" fill="#d9483b" stroke="#ffffff" stroke-width="0.9"/>',
    '<circle cx="5" cy="15" r="2.3" fill="#d9483b" stroke="#ffffff" stroke-width="0.9"/>',
    '<circle cx="15" cy="15" r="2.3" fill="#d9483b" stroke="#ffffff" stroke-width="0.9"/>',
  ].join(''),

  'element-set': [
    '<rect x="3.5" y="10" width="6.2" height="6.5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<rect x="9.7" y="10" width="6.8" height="6.5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<rect x="3.5" y="3.5" width="6.2" height="6.5" fill="#fbd7d2" stroke="#d9483b" stroke-width="1.5" stroke-linejoin="round"/>',
  ].join(''),

  surface: [
    '<rect x="3.5" y="3.5" width="6.2" height="6.5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<rect x="3.5" y="10" width="6.2" height="6.5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<rect x="9.7" y="10" width="6.8" height="6.5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<rect x="3.5" y="3.5" width="2.8" height="13" fill="#d9483b"/>',
    '<line x1="3.5" y1="10" x2="6.3" y2="10" stroke="#ffffff" stroke-width="1"/>',
  ].join(''),

  feature: [
    '<rect x="3.5" y="3.5" width="5.5" height="5.5" rx="0.8" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35"/>',
    '<rect x="11" y="3.5" width="5.5" height="5.5" rx="0.8" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35"/>',
    '<rect x="3.5" y="11" width="5.5" height="5.5" rx="0.8" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35"/>',
    '<rect x="11" y="11" width="5.5" height="5.5" rx="0.8" fill="#fbd7d2" stroke="#d9483b" stroke-width="1.45"/>',
  ].join(''),

  'reference-point': [
    '<line x1="10" y1="3" x2="10" y2="6" stroke="#6a7f96" stroke-width="1.3" stroke-linecap="round"/>',
    '<line x1="10" y1="14" x2="10" y2="17" stroke="#6a7f96" stroke-width="1.3" stroke-linecap="round"/>',
    '<line x1="3" y1="10" x2="6" y2="10" stroke="#6a7f96" stroke-width="1.3" stroke-linecap="round"/>',
    '<line x1="14" y1="10" x2="17" y2="10" stroke="#6a7f96" stroke-width="1.3" stroke-linecap="round"/>',
    '<circle cx="10" cy="10" r="3.4" fill="#d9483b" stroke="#ffffff" stroke-width="1"/>',
  ].join(''),

  cylinder: [
    '<path d="M5 5.6v8.8c0 1.3 2.2 2.3 5 2.3s5-1 5-2.3V5.6" fill="#dce5f2" stroke="#3c526b" stroke-width="1.4" stroke-linejoin="round"/>',
    '<ellipse cx="10" cy="5.6" rx="5" ry="2.2" fill="#edf2ff" stroke="#3c526b" stroke-width="1.4"/>',
  ].join(''),

  'coordinate-system': [
    '<path d="M8 11.5V3.5M6.2 5.4L8 3.2l1.8 2.2" fill="none" stroke="#1f8a68" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>',
    '<path d="M8 11.5H16.5M14.5 9.7l2.2 1.8-2.2 1.8" fill="none" stroke="#d9483b" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>',
    '<path d="M8 11.5L3.6 16M3.5 13.7l-.2 2.6 2.6-.3" fill="none" stroke="#2455d4" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>',
    '<circle cx="8" cy="11.5" r="1.4" fill="#344b66"/>',
  ].join(''),

  material: [
    '<path d="M4 3.5V16h12.8" fill="none" stroke="#4b617a" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"/>',
    '<path d="M2.8 5L4 3.2L5.2 5M15.2 14.8L17 16l-1.8 1.2" fill="none" stroke="#4b617a" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"/>',
    '<path d="M4.8 15.2L7.8 8.2C8.7 6.1 10.1 5.6 12.2 5.6H16" fill="none" stroke="#d9483b" stroke-width="1.9" stroke-linecap="round"/>',
  ].join(''),

  section: [
    '<rect x="3.2" y="3.8" width="6.2" height="12.4" rx="0.6" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35"/>',
    '<line x1="6.3" y1="4.4" x2="6.3" y2="15.6" stroke="#8da4bf" stroke-width="1.2"/>',
    '<polygon points="11.6,5.2 15.8,3.6 15.8,14.8 11.6,16.4" fill="#edf2ff" stroke="#2455d4" stroke-width="1.35" stroke-linejoin="round"/>',
    '<line x1="17.5" y1="5" x2="17.5" y2="15" stroke="#8da4bf" stroke-width="1.2" stroke-linecap="round"/>',
  ].join(''),

  constraint: [
    '<line x1="5" y1="10" x2="12.8" y2="5" stroke="#4b617a" stroke-width="1.3"/>',
    '<line x1="5" y1="10" x2="12.8" y2="10" stroke="#4b617a" stroke-width="1.3"/>',
    '<line x1="5" y1="10" x2="12.8" y2="15" stroke="#4b617a" stroke-width="1.3"/>',
    '<rect x="12.6" y="3.2" width="4.2" height="3.8" fill="#dce5f2" stroke="#3c526b" stroke-width="1.2"/>',
    '<rect x="12.6" y="8.1" width="4.2" height="3.8" fill="#dce5f2" stroke="#3c526b" stroke-width="1.2"/>',
    '<rect x="12.6" y="13" width="4.2" height="3.8" fill="#dce5f2" stroke="#3c526b" stroke-width="1.2"/>',
    '<circle cx="4.8" cy="10" r="2.3" fill="#d9483b" stroke="#ffffff" stroke-width="0.8"/>',
  ].join(''),

  contact: [
    '<rect x="2.8" y="2.8" width="6.2" height="6.2" rx="0.6" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35"/>',
    '<rect x="11" y="11" width="6.2" height="6.2" rx="0.6" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35"/>',
    '<path d="M10 6.2v7.6M6.2 10h7.6M7.4 7.4l5.2 5.2M12.6 7.4l-5.2 5.2" stroke="#d9483b" stroke-width="1.45" stroke-linecap="round"/>',
  ].join(''),

  interaction: [
    '<path d="M3 3h5.5A5.5 5.5 0 0 1 3 8.5Z" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<path d="M17 17h-5.5A5.5 5.5 0 0 1 17 11.5Z" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<polyline points="6.2,9.5 8.5,8.2 9.5,10.8 11.8,9.5" fill="none" stroke="#d9483b" stroke-width="1.45" stroke-linecap="round" stroke-linejoin="round"/>',
    '<polyline points="8.2,12.5 10.5,11.2 11.5,13.8 13.8,12.5" fill="none" stroke="#d9483b" stroke-width="1.45" stroke-linecap="round" stroke-linejoin="round"/>',
  ].join(''),

  'contact-pair': [
    '<path d="M3.2 3.2h6.3A6.3 6.3 0 0 1 3.2 9.5Z" fill="#fbd7d2" stroke="#d9483b" stroke-width="1.4" stroke-linejoin="round"/>',
    '<path d="M16.8 16.8h-6.3a6.3 6.3 0 0 1 6.3-6.3Z" fill="#ebe3ff" stroke="#6e4ad6" stroke-width="1.4" stroke-linejoin="round"/>',
  ].join(''),

  distribution: [
    '<polygon points="3.5,3.5 16.5,3.5 16.5,16.5 3.5,16.5" fill="#dce5f2"/>',
    '<polygon points="3.5,3.5 10.5,3.5 3.5,10.5" fill="#e87a6c"/>',
    '<polygon points="10.5,3.5 16.5,3.5 3.5,16.5 3.5,10.5" fill="#f2b88d"/>',
    '<polygon points="16.5,3.5 16.5,10.5 10.5,16.5 3.5,16.5" fill="#8fb3f2"/>',
    '<polygon points="16.5,10.5 16.5,16.5 10.5,16.5" fill="#2455d4"/>',
    '<rect x="3.5" y="3.5" width="13" height="13" rx="1" fill="none" stroke="#3c526b" stroke-width="1.4"/>',
  ].join(''),

  amplitude: [
    '<path d="M4 3.5V16h12.8" fill="none" stroke="#4b617a" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"/>',
    '<path d="M2.8 5L4 3.2L5.2 5M15.2 14.8L17 16l-1.8 1.2" fill="none" stroke="#4b617a" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"/>',
    '<path d="M4.8 14.6h2.1c2.4 0 2.2-9 4.7-9h4.2" fill="none" stroke="#2455d4" stroke-width="1.9" stroke-linecap="round"/>',
  ].join(''),

  'initial-condition': [
    '<rect x="2.5" y="4" width="15" height="12" rx="1.8" fill="#edf2f9" stroke="#3c526b" stroke-width="1.4"/>',
    '<path d="M7.5 6.8v6.2M5.7 8.8h3.6" fill="none" stroke="#d9483b" stroke-width="1.5" stroke-linecap="round"/>',
    '<ellipse cx="12.8" cy="11.6" rx="1.8" ry="2.2" fill="none" stroke="#d9483b" stroke-width="1.4"/>',
  ].join(''),

  steps: [
    '<polygon points="3,4.5 7.8,4.5 11.2,10 7.8,15.5 3,15.5 6.2,10" fill="#d9e6ff" stroke="#2455d4" stroke-width="1.35" stroke-linejoin="round"/>',
    '<polygon points="9.2,4.5 14,4.5 17.4,10 14,15.5 9.2,15.5 12.4,10" fill="#edf2ff" stroke="#2455d4" stroke-width="1.35" stroke-linejoin="round"/>',
  ].join(''),

  step: [
    '<polygon points="5,4 11.5,4 15.6,10 11.5,16 5,16 8.8,10" fill="#d9e6ff" stroke="#2455d4" stroke-width="1.45" stroke-linejoin="round"/>',
  ].join(''),

  'history-output': [
    '<path d="M4 3.5V16h12.8" fill="none" stroke="#4b617a" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"/>',
    '<path d="M5 12.5C6.5 6.5 8 6.5 9.8 10.2C11.4 13.4 13.2 12.2 15.8 5.8" fill="none" stroke="#d9483b" stroke-width="1.8" stroke-linecap="round"/>',
  ].join(''),

  'field-output': [
    '<rect x="4" y="3.5" width="2.4" height="12.5" fill="#d9483b"/>',
    '<rect x="6.4" y="3.5" width="2.4" height="12.5" fill="#f0a268"/>',
    '<rect x="8.8" y="10" width="2.5" height="6" fill="#d6e2f2"/>',
    '<rect x="11.3" y="10" width="2.4" height="6" fill="#6b99eb"/>',
    '<rect x="13.7" y="10" width="2.3" height="6" fill="#2455d4"/>',
    '<path d="M4 3.5h4.8V10H16v6H4Z" fill="none" stroke="#3c526b" stroke-width="1.4" stroke-linejoin="round"/>',
  ].join(''),

  boundary: [
    '<rect x="4" y="3" width="5.2" height="5.5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<rect x="4" y="8.5" width="5.2" height="5" fill="#cfdcef" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<rect x="9.2" y="8.5" width="5.8" height="5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<line x1="3.5" y1="14.2" x2="15.8" y2="14.2" stroke="#d9483b" stroke-width="1.35" stroke-linecap="round"/>',
    '<path d="M5.5 14.3L3.8 17M8.8 14.3L7.1 17M12.1 14.3L10.4 17M15.2 14.3L13.5 17" stroke="#d9483b" stroke-width="1.35" stroke-linecap="round"/>',
  ].join(''),

  'support-fixed': [
    '<polygon points="10,4.5 14.8,13 5.2,13" fill="#fbd7d2" stroke="#d9483b" stroke-width="1.45" stroke-linejoin="round"/>',
    '<circle cx="10" cy="4.4" r="1.7" fill="#d9483b"/>',
    '<line x1="3.5" y1="13.2" x2="16.5" y2="13.2" stroke="#3c526b" stroke-width="1.5" stroke-linecap="round"/>',
    '<path d="M5.6 13.4L3.8 16.8M8.8 13.4L7 16.8M12 13.4L10.2 16.8M15.2 13.4L13.4 16.8" stroke="#3c526b" stroke-width="1.35" stroke-linecap="round"/>',
  ].join(''),

  load: [
    '<rect x="3.5" y="4.5" width="5.2" height="5.5" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<rect x="3.5" y="10" width="5.2" height="6" fill="#cfdcef" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<rect x="8.7" y="10" width="6.8" height="6" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<path d="M13 2.5v6.5M10.5 6.8L13 9.4l2.5-2.6" fill="none" stroke="#d9483b" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"/>',
  ].join(''),

  'defined-field': [
    '<rect x="4" y="3.5" width="2.4" height="12.5" fill="#2455d4"/>',
    '<rect x="6.4" y="3.5" width="2.4" height="12.5" fill="#7aa4ee"/>',
    '<rect x="8.8" y="10" width="2.5" height="6" fill="#dce5f2"/>',
    '<rect x="11.3" y="10" width="2.4" height="6" fill="#f0a268"/>',
    '<rect x="13.7" y="10" width="2.3" height="6" fill="#d9483b"/>',
    '<path d="M4 3.5h4.8V10H16v6H4Z" fill="none" stroke="#3c526b" stroke-width="1.4" stroke-linejoin="round"/>',
  ].join(''),

  analysis: [
    '<rect x="3" y="6.5" width="5.5" height="9.5" rx="0.8" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3"/>',
    '<rect x="7.2" y="3.5" width="5.5" height="9.5" rx="0.8" fill="#edf2ff" stroke="#2455d4" stroke-width="1.3"/>',
    '<rect x="11.5" y="7" width="5.5" height="9.5" rx="0.8" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3"/>',
    '<line x1="8.8" y1="6.3" x2="11.1" y2="6.3" stroke="#2455d4" stroke-width="1.3" stroke-linecap="round"/>',
  ].join(''),

  results: [
    '<rect x="3" y="5" width="3.5" height="5" fill="#d9483b"/>',
    '<rect x="6.5" y="5" width="3.5" height="5" fill="#f0a268"/>',
    '<rect x="10" y="5" width="3.5" height="5" fill="#82aaf0"/>',
    '<rect x="13.5" y="5" width="3.5" height="5" fill="#2455d4"/>',
    '<rect x="3" y="10" width="3.5" height="5" fill="#e87a6c"/>',
    '<rect x="6.5" y="10" width="3.5" height="5" fill="#dce5f2"/>',
    '<rect x="10" y="10" width="3.5" height="5" fill="#5b8ce6"/>',
    '<rect x="13.5" y="10" width="3.5" height="5" fill="#1e44b0"/>',
    '<rect x="3" y="5" width="14" height="10" rx="1" fill="none" stroke="#344b66" stroke-width="1.4"/>',
    '<line x1="10" y1="5" x2="10" y2="15" stroke="#ffffff" stroke-width="0.9"/>',
    '<line x1="3" y1="10" x2="17" y2="10" stroke="#ffffff" stroke-width="0.9"/>',
  ].join(''),

  export: [
    '<path d="M4.5 3h6.8l3.2 3.2V17h-10Z" fill="#edf2ff" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<path d="M9.2 10.5h7.2M14.2 8.2l2.4 2.3-2.4 2.3" fill="none" stroke="#2455d4" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"/>',
  ].join(''),

  upload: [
    '<path d="M4.5 13.5v2.2a1.3 1.3 0 0 0 1.3 1.3h8.4a1.3 1.3 0 0 0 1.3-1.3v-2.2" fill="none" stroke="#3c526b" stroke-width="1.45" stroke-linecap="round"/>',
    '<path d="M10 12.5V4.2M7 7l3-3 3 3" fill="none" stroke="#2455d4" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"/>',
  ].join(''),

  project: [
    '<rect x="3" y="3.5" width="14" height="13" rx="2" fill="#edf2ff" stroke="#3c526b" stroke-width="1.35"/>',
    '<polygon points="10,6.2 13.8,8.3 10,10.4 6.2,8.3" fill="#ffffff" stroke="#2455d4" stroke-width="1.2" stroke-linejoin="round"/>',
    '<polygon points="6.2,8.3 10,10.4 10,14.2 6.2,12.1" fill="#cfe0fc" stroke="#2455d4" stroke-width="1.2" stroke-linejoin="round"/>',
    '<polygon points="13.8,8.3 10,10.4 10,14.2 13.8,12.1" fill="#9bbbf5" stroke="#2455d4" stroke-width="1.2" stroke-linejoin="round"/>',
  ].join(''),

  edit: [
    '<path d="M12.8 4.2l3 3-8.5 8.5H4.3v-3Z" fill="#edf2ff" stroke="#2455d4" stroke-width="1.45" stroke-linejoin="round"/>',
    '<line x1="11" y1="6" x2="14" y2="9" stroke="#2455d4" stroke-width="1.35"/>',
  ].join(''),

  rename: [
    '<path d="M4 6.5h12M4 13.5h7.5" stroke="#4b617a" stroke-width="1.4" stroke-linecap="round"/>',
    '<path d="M13.5 9.5v6.5M12 9.5h3M12 16h3" stroke="#2455d4" stroke-width="1.45" stroke-linecap="round"/>',
  ].join(''),

  duplicate: [
    '<rect x="7" y="6.5" width="8.5" height="9.5" rx="1.2" fill="#edf2ff" stroke="#2455d4" stroke-width="1.35"/>',
    '<path d="M12.5 6.5V4.8A1.2 1.2 0 0 0 11.3 3.6H5.2A1.2 1.2 0 0 0 4 4.8v7.7a1.2 1.2 0 0 0 1.2 1.2H7" fill="none" stroke="#4b617a" stroke-width="1.35"/>',
  ].join(''),

  toggle: [
    '<path d="M10 4v5.2" stroke="#2455d4" stroke-width="1.6" stroke-linecap="round"/>',
    '<path d="M6.4 6.3a5.5 5.5 0 1 0 7.2 0" fill="none" stroke="#4b617a" stroke-width="1.5" stroke-linecap="round"/>',
  ].join(''),

  'copy-conditions': [
    '<polygon points="3,5 7.5,5 10,10 7.5,15 3,15 5.4,10" fill="#dce5f2" stroke="#4b617a" stroke-width="1.25" stroke-linejoin="round"/>',
    '<polygon points="10.2,5 14.7,5 17.2,10 14.7,15 10.2,15 12.6,10" fill="#d9e6ff" stroke="#2455d4" stroke-width="1.25" stroke-linejoin="round"/>',
  ].join(''),

  remove: [
    '<path d="M4.5 6.2h11M7.8 6.2V4.5h4.4v1.7M6 6.2l.8 9.8h6.4l.8-9.8" fill="none" stroke="#b9382c" stroke-width="1.45" stroke-linecap="round" stroke-linejoin="round"/>',
    '<line x1="8.7" y1="8.8" x2="8.7" y2="13.5" stroke="#b9382c" stroke-width="1.3" stroke-linecap="round"/>',
    '<line x1="11.3" y1="8.8" x2="11.3" y2="13.5" stroke="#b9382c" stroke-width="1.3" stroke-linecap="round"/>',
  ].join(''),

  'mesh-append': [
    '<rect x="2.8" y="8.2" width="5.2" height="5.2" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<rect x="8" y="8.2" width="5.2" height="5.2" fill="#cfdcef" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<rect x="8" y="3" width="5.2" height="5.2" fill="#edf2ff" stroke="#2455d4" stroke-width="1.3" stroke-linejoin="round"/>',
    '<path d="M15.2 12.2v5M12.7 14.7h5" stroke="#2455d4" stroke-width="1.7" stroke-linecap="round"/>',
  ].join(''),

  'mesh-transform': [
    '<rect x="3" y="8.2" width="6.2" height="6.8" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<rect x="10.8" y="4.5" width="6.2" height="6.8" fill="#edf2ff" stroke="#2455d4" stroke-width="1.35" stroke-dasharray="2 1.2" stroke-linejoin="round"/>',
    '<path d="M6.2 7.2C7.4 4.8 9.2 4.4 10.6 5.2M9.2 3.8l1.6 1.5-2 .6" fill="none" stroke="#2455d4" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"/>',
  ].join(''),

  'mesh-quality': [
    '<polygon points="3.5,15.5 9.5,4.2 15.5,15.5" fill="#edf2ff" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<circle cx="13.5" cy="7.5" r="3.2" fill="#fff3f1" stroke="#d9483b" stroke-width="1.4"/>',
    '<path d="M12.2 7.5l1 1 1.9-2" fill="none" stroke="#1f8a68" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"/>',
  ].join(''),

  'visibility-on': [
    '<path d="M2.5 10c2-3.4 4.6-5 7.5-5s5.5 1.6 7.5 5c-2 3.4-4.6 5-7.5 5s-5.5-1.6-7.5-5Z" fill="#edf2ff" stroke="#3c526b" stroke-width="1.4" stroke-linejoin="round"/>',
    '<circle cx="10" cy="10" r="2.3" fill="#2455d4"/>',
  ].join(''),

  'visibility-off': [
    '<path d="M3 10c1.9-3.1 4.3-4.6 7-4.6 2.7 0 5.1 1.5 7 4.6-1.9 3.1-4.3 4.6-7 4.6-2.7 0-5.1-1.5-7-4.6Z" fill="none" stroke="#8a99ab" stroke-width="1.35" stroke-linejoin="round"/>',
    '<line x1="3.5" y1="16.2" x2="16.5" y2="3.8" stroke="#b9382c" stroke-width="1.55" stroke-linecap="round"/>',
  ].join(''),

  projection: [
    '<polygon points="10,2.8 16.5,6.2 10,9.6 3.5,6.2" fill="#edf2ff" stroke="#2455d4" stroke-width="1.3" stroke-linejoin="round"/>',
    '<polygon points="3.5,6.2 10,9.6 10,16.8 3.5,13.4" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<polygon points="16.5,6.2 10,9.6 10,16.8 16.5,13.4" fill="#cfdcef" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
  ].join(''),

  'box-zoom': [
    '<rect x="3" y="3" width="10.5" height="10.5" rx="1" fill="#edf2ff" stroke="#2455d4" stroke-width="1.35" stroke-dasharray="2.4 1.6"/>',
    '<circle cx="13.5" cy="13.5" r="2.6" fill="#ffffff" stroke="#3c526b" stroke-width="1.35"/>',
    '<line x1="15.4" y1="15.4" x2="17.5" y2="17.5" stroke="#3c526b" stroke-width="1.6" stroke-linecap="round"/>',
  ].join(''),

  'cad-split': [
    '<rect x="3" y="4" width="5.2" height="12" rx="0.6" fill="#dce5f2" stroke="#3c526b" stroke-width="1.35"/>',
    '<rect x="11.8" y="4" width="5.2" height="12" rx="0.6" fill="#edf2ff" stroke="#2455d4" stroke-width="1.35"/>',
    '<line x1="10" y1="2.2" x2="10" y2="17.8" stroke="#d9483b" stroke-width="1.5" stroke-dasharray="2.3 1.5" stroke-linecap="round"/>',
  ].join(''),

  'cad-repair': [
    '<polygon points="10,2.8 16.5,6.5 16.5,13.5 10,17.2 3.5,13.5 3.5,6.5" fill="#edf2ff" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<path d="M7.2 10.2l2 2 3.8-4.2" fill="none" stroke="#1f8a68" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>',
  ].join(''),

  'cad-export': [
    '<polygon points="9,3.2 14.5,6.3 9,9.4 3.5,6.3" fill="#edf2ff" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<polygon points="3.5,6.3 9,9.4 9,15.4 3.5,12.3" fill="#dce5f2" stroke="#3c526b" stroke-width="1.3" stroke-linejoin="round"/>',
    '<path d="M11 13h6M14.5 10.5L17 13l-2.5 2.5" fill="none" stroke="#2455d4" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"/>',
  ].join(''),

  mesher: [
    '<polygon points="10,2.8 17,15.8 3,15.8" fill="#edf2ff" stroke="#3c526b" stroke-width="1.35" stroke-linejoin="round"/>',
    '<line x1="10" y1="2.8" x2="10" y2="15.8" stroke="#2455d4" stroke-width="1.2"/>',
    '<line x1="6.5" y1="9.3" x2="13.5" y2="9.3" stroke="#2455d4" stroke-width="1.2"/>',
    '<line x1="6.5" y1="9.3" x2="10" y2="15.8" stroke="#2455d4" stroke-width="1.1"/>',
    '<line x1="13.5" y1="9.3" x2="10" y2="15.8" stroke="#2455d4" stroke-width="1.1"/>',
  ].join(''),

  thermal: [
    '<rect x="8" y="3" width="4" height="9.2" rx="2" fill="#fbd7d2" stroke="#d9483b" stroke-width="1.35"/>',
    '<circle cx="10" cy="14" r="3" fill="#d9483b" stroke="#ffffff" stroke-width="0.8"/>',
    '<line x1="10" y1="7" x2="10" y2="13.5" stroke="#d9483b" stroke-width="1.6" stroke-linecap="round"/>',
    '<path d="M14.2 5.5c1.1 1 .8 2.2 0 3.2M14.2 9.5c1.1 1 .8 2.2 0 3.2" fill="none" stroke="#e06d2c" stroke-width="1.25" stroke-linecap="round"/>',
  ].join(''),

  frequency: [
    '<path d="M2.8 10h14.4" stroke="#9bb0c9" stroke-width="1.1" stroke-dasharray="2 1.5"/>',
    '<path d="M2.8 10C5.2 3.2 7.6 3.2 10 10C12.4 16.8 14.8 16.8 17.2 10" fill="none" stroke="#2455d4" stroke-width="1.9" stroke-linecap="round"/>',
    '<circle cx="6.4" cy="4.9" r="1.4" fill="#d9483b"/>',
    '<circle cx="13.6" cy="15.1" r="1.4" fill="#d9483b"/>',
  ].join(''),

  'solver-run': [
    '<circle cx="10" cy="10" r="6.8" fill="#edf2ff" stroke="#2455d4" stroke-width="1.45"/>',
    '<polygon points="8.2,6.6 14.4,10 8.2,13.4" fill="#2455d4" stroke="#2455d4" stroke-width="0.8" stroke-linejoin="round"/>',
  ].join(''),
};

const SYMBOL_TONES: Record<SymbolId, SymbolTone> = {
  model: 'blue',
  geometry: 'slate',
  mesh: 'slate',
  part: 'slate',
  'node-set': 'red',
  'element-set': 'red',
  surface: 'red',
  feature: 'slate',
  'reference-point': 'red',
  cylinder: 'slate',
  'coordinate-system': 'teal',
  material: 'red',
  section: 'blue',
  constraint: 'red',
  contact: 'red',
  interaction: 'red',
  'contact-pair': 'violet',
  distribution: 'blue',
  amplitude: 'blue',
  'initial-condition': 'red',
  steps: 'blue',
  step: 'blue',
  'history-output': 'red',
  'field-output': 'blue',
  boundary: 'red',
  'support-fixed': 'red',
  load: 'red',
  'defined-field': 'blue',
  analysis: 'blue',
  results: 'blue',
  export: 'blue',
  upload: 'blue',
  project: 'blue',
  edit: 'blue',
  rename: 'slate',
  duplicate: 'blue',
  toggle: 'slate',
  'copy-conditions': 'blue',
  remove: 'red',
  'mesh-append': 'blue',
  'mesh-transform': 'blue',
  'mesh-quality': 'teal',
  'visibility-on': 'blue',
  'visibility-off': 'slate',
  projection: 'blue',
  'box-zoom': 'blue',
  'cad-split': 'red',
  'cad-repair': 'teal',
  'cad-export': 'blue',
  mesher: 'blue',
  thermal: 'red',
  frequency: 'teal',
  'solver-run': 'blue',
};

export function symbolTone(id: SymbolId): SymbolTone {
  return SYMBOL_TONES[id];
}

export function symbolMarkup(id: SymbolId): string {
  return SYMBOL_MARKUP[id];
}

export function nodeSymbol(node: Pick<ActionTreeNode, 'key' | 'kind' | 'editor' | 'creator'>): SymbolId {
  if (node.kind === 'model') return 'model';
  if (node.kind === 'collection') {
    const k = node.key;
    if (k === 'model/geometry') return 'geometry';
    if (k === 'model/geometry/volumes') return 'geometry';
    if (k === 'model/geometry/faces') return 'surface';
    if (k === 'model/geometry/mesh-setup') return 'mesher';
    if (k === 'model/mesh') return 'mesh';
    if (k === 'model/mesh/parts') return 'part';
    if (k === 'model/mesh/node-sets' || node.creator === 'node-set') return 'node-set';
    if (k === 'model/mesh/element-sets' || node.creator === 'element-set') return 'element-set';
    if (k === 'model/mesh/surfaces' || node.creator === 'surface') return 'surface';
    if (k === 'model/features') return 'feature';
    if (k === 'model/features/reference-points') return 'reference-point';
    if (k === 'model/features/cylinders') return 'cylinder';
    if (k === 'model/features/coordinate-systems') return 'coordinate-system';
    if (k === 'model/materials' || node.creator === 'material') return 'material';
    if (k === 'model/sections' || node.creator === 'section') return 'section';
    if (k === 'model/constraints') return 'constraint';
    if (k === 'model/contacts') return 'contact';
    if (k === 'model/contacts/interactions') return 'interaction';
    if (k === 'model/contacts/pairs') return 'contact-pair';
    if (k === 'model/distributions') return 'distribution';
    if (k === 'model/amplitudes' || node.creator === 'amplitude') return 'amplitude';
    if (k === 'model/initial-conditions') return 'initial-condition';
    if (k === 'model/steps' || node.creator === 'step') return 'steps';
    if (k.endsWith('/history-outputs') || node.creator === 'history-output') return 'history-output';
    if (k.endsWith('/field-outputs') || node.creator === 'field-output') return 'field-output';
    if (k.endsWith('/bcs') || node.creator === 'boundary') return 'boundary';
    if (k.endsWith('/loads') || node.creator === 'force') return 'load';
    if (k.endsWith('/defined-fields')) return 'defined-field';
    if (k === 'model/keywords' || node.creator === 'keywords') return 'analysis';
    if (k === 'analyses') return 'analysis';
    return 'mesh';
  }
  switch (node.kind) {
    case 'cad-source': return 'geometry';
    case 'cad-volume': return 'geometry';
    case 'cad-face': return 'surface';
    case 'mesh-setup': return 'mesher';
    case 'part': return 'part';
    case 'node-set': return 'node-set';
    case 'element-set': return 'element-set';
    case 'surface': return 'surface';
    case 'reference-point': return 'reference-point';
    case 'cylinder': return 'cylinder';
    case 'coordinate-system': return 'coordinate-system';
    case 'material': return 'material';
    case 'section': return 'section';
    case 'constraint': return 'constraint';
    case 'interaction': return 'interaction';
    case 'contact-pair': return 'contact-pair';
    case 'distribution': return 'distribution';
    case 'amplitude': return 'amplitude';
    case 'initial-condition': return 'initial-condition';
    case 'step': return 'step';
    case 'history-output': return 'history-output';
    case 'field-output': return 'field-output';
    case 'boundary': return node.editor === 'temperature-bc' ? 'thermal' : 'boundary';
    case 'load': return node.editor === 'thermal-load' ? 'thermal' : 'load';
    case 'defined-field': return 'defined-field';
    case 'keyword': return 'analysis';
    case 'analysis-job': return 'solver-run';
    default: return 'model';
  }
}

export function nodeCategory(node: Pick<ActionTreeNode, 'key' | 'kind' | 'editor' | 'creator'>): string {
  const sym = nodeSymbol(node);
  const labels: Record<SymbolId, string> = {
    model: 'Model',
    geometry: 'Geometry',
    mesh: 'Mesh',
    part: 'Mesh Part',
    'node-set': 'Node Set',
    'element-set': 'Element Set',
    surface: 'Surface',
    feature: 'Features',
    'reference-point': 'Reference Point',
    cylinder: 'Cylinder',
    'coordinate-system': 'Coordinate System',
    material: 'Material',
    section: 'Section',
    constraint: 'Constraint',
    contact: 'Contact',
    interaction: 'Surface Interaction',
    'contact-pair': 'Contact Pair',
    distribution: 'Distribution',
    amplitude: 'Amplitude',
    'initial-condition': 'Initial Condition',
    steps: 'Analysis Steps',
    step: 'Static Step',
    'history-output': 'History Output',
    'field-output': 'Field Output',
    boundary: 'Boundary Condition',
    'support-fixed': 'Fixed Support',
    load: 'Load',
    'defined-field': 'Defined Field',
    analysis: 'Analysis',
    results: 'Results',
    export: 'Export',
    upload: 'Upload',
    project: 'Project',
    edit: 'Edit',
    rename: 'Rename',
    duplicate: 'Duplicate',
    toggle: 'State',
    'copy-conditions': 'Step Conditions',
    remove: 'Remove',
    'mesh-append': 'Append Mesh',
    'mesh-transform': 'Mesh Transform',
    'mesh-quality': 'Mesh Quality',
    'visibility-on': 'Visible',
    'visibility-off': 'Hidden',
    projection: 'Projection',
    'box-zoom': 'Box Zoom',
    'cad-split': 'CAD Edit',
    'cad-repair': 'CAD Repair',
    'cad-export': 'CAD Export',
    mesher: 'Mesher Setup',
    thermal: 'Thermal',
    frequency: 'Modal / Buckling',
    'solver-run': 'Solver Job',
  };
  return labels[sym];
}

export function actionSymbol(action: string): SymbolId {
  if (action === 'analysis-job-run' || action === 'analysis-job-inspect' || action.startsWith('custom-tool:')) return 'solver-run';
  if (action === 'keywords-edit') return 'analysis';
  if (action === 'unit-system-save') return 'model';
  if (action === 'contact-auto-detect') return 'contact-pair';
  if (action === 'model-properties-save' || action === 'material-properties-save') return 'thermal';
  if (action.startsWith('analysis-step-')) return 'frequency';
  if (action.startsWith('initial-temp-')) return 'initial-condition';
  if (action.startsWith('defined-temp-')) return 'defined-field';
  if (action.startsWith('temp-bc-') || action.startsWith('thermal-load-')) return 'thermal';
  if (action === 'geometry-info') return 'geometry';
  if (action === 'geometry-remesh') return 'mesher';
  if (action === 'geometry-transform') return 'mesh-transform';
  if (action === 'geometry-edit') return 'cad-split';
  if (action === 'geometry-export') return 'cad-export';
  if (action === 'mesh-append') return 'mesh-append';
  if (action === 'mesh-transform') return 'mesh-transform';
  if (action === 'mesh-quality') return 'mesh-quality';
  if (action === 'mesh-delete-elements') return 'remove';
  if (action.startsWith('part-')) return 'part';
  if (action.startsWith('cs-')) return 'coordinate-system';
  if (action === 'support-add') return 'support-fixed';
  if (action.startsWith('boundary-')) return 'boundary';
  if (action.startsWith('material-')) return 'material';
  if (action.startsWith('section-')) return 'section';
  if (action.startsWith('nodeset-')) return 'node-set';
  if (action.startsWith('elementset-')) return 'element-set';
  if (action.startsWith('surface-')) return 'surface';
  if (action.startsWith('rp-force-')) return 'load';
  if (action.startsWith('rp-')) return 'reference-point';
  if (action.startsWith('constraint-')) return 'constraint';
  if (action.startsWith('interaction-')) return 'interaction';
  if (action.startsWith('contact-pair-')) return 'contact-pair';
  if (action.startsWith('amplitude-')) return 'amplitude';
  if (action.startsWith('force-') || action.startsWith('traction-') || action.startsWith('pressure-') ||
      action.startsWith('gravity-') || action.startsWith('centrifugal-')) return 'load';
  if (action.startsWith('field-output-')) return 'field-output';
  if (action.startsWith('history-output-')) return 'history-output';
  if (action.startsWith('step-')) return 'step';
  return 'model';
}

export function actionMenuSymbol(action: string): SymbolId {
  if (action.endsWith('-add')) return actionSymbol(action);
  if (action === 'amplitude-assign') return 'amplitude';
  if (action === 'section-assign') return 'section';
  if (action === 'material-density-save' || action === 'material-plastic-save') return 'material';
  if (action === 'material-properties-save' || action === 'model-properties-save') return 'thermal';
  if (action === 'analysis-job-run' || action === 'analysis-job-inspect' || action.startsWith('custom-tool:')) return 'solver-run';
  if (action === 'keywords-edit') return 'analysis';
  if (action === 'unit-system-save') return 'model';
  if (action === 'contact-auto-detect') return 'contact-pair';
  if (action.endsWith('-save')) return 'edit';
  if (action.endsWith('-rename')) return 'rename';
  if (action.endsWith('-duplicate')) return 'duplicate';
  if (action.endsWith('-active')) return 'toggle';
  if (action === 'step-copy-conditions' || action.endsWith('-propagate')) return 'copy-conditions';
  if (action.endsWith('-remove')) return 'remove';
  return actionSymbol(action);
}

export function actionCategory(action: string): string {
  if (action === 'analysis-job-run' || action === 'analysis-job-inspect') return 'Hosted Analysis';
  if (action === 'model-properties-save') return 'Physical Constants';
  if (action === 'material-properties-save') return 'Thermal & T-Dependent Material';
  if (action.startsWith('analysis-step-')) return 'Analysis Step';
  if (action.startsWith('initial-temp-')) return 'Initial Temperature';
  if (action.startsWith('defined-temp-')) return 'Defined Temperature';
  if (action.startsWith('temp-bc-')) return 'Temperature BC';
  if (action.startsWith('thermal-load-')) return 'Thermal Load';
  if (action === 'geometry-info') return 'Geometry & Capabilities';
  if (action === 'geometry-remesh') return 'Gmsh Mesher';
  if (action === 'geometry-transform') return 'CAD Transform';
  if (action === 'geometry-edit') return 'CAD Operations';
  if (action === 'geometry-export') return 'CAD Export';
  if (action === 'mesh-append') return 'Mesh Append';
  if (action === 'mesh-transform') return 'Mesh Transform';
  if (action === 'mesh-quality') return 'Mesh Quality';
  if (action === 'mesh-delete-elements') return 'Mesh Maintenance';
  if (action.startsWith('part-')) return 'Mesh Part';
  if (action.startsWith('cs-')) return 'Coordinate System';
  if (action === 'support-add') return 'Fixed Support';
  if (action.startsWith('boundary-')) return 'Boundary Condition';
  if (action.startsWith('material-')) return 'Material';
  if (action.startsWith('section-')) return 'Solid Section';
  if (action.startsWith('nodeset-')) return 'Node Set';
  if (action.startsWith('elementset-')) return 'Element Set';
  if (action.startsWith('surface-')) return 'Surface';
  if (action.startsWith('rp-force-')) return 'Reference-Point Force';
  if (action.startsWith('rp-')) return 'Reference Point';
  if (action.startsWith('constraint-tie-')) return 'Tie Constraint';
  if (action.startsWith('constraint-rigid-')) return 'Rigid Body';
  if (action.startsWith('constraint-spring-')) return 'Surface Spring';
  if (action.startsWith('constraint-')) return 'Constraint';
  if (action.startsWith('interaction-')) return 'Surface Interaction';
  if (action.startsWith('contact-pair-')) return 'Contact Pair';
  if (action.startsWith('amplitude-')) return 'Amplitude';
  if (action.startsWith('traction-')) return 'Surface Traction';
  if (action.startsWith('pressure-')) return 'Pressure Load';
  if (action.startsWith('gravity-')) return 'Gravity Load';
  if (action.startsWith('centrifugal-')) return 'Centrifugal Load';
  if (action.startsWith('force-')) return 'Nodal Force';
  if (action.startsWith('field-output-')) return 'Field Output';
  if (action.startsWith('history-output-')) return 'History Output';
  if (action.startsWith('step-')) return 'Static Step';
  return 'Model';
}

export function createSymbolElement(id: SymbolId, className = 'ppm-symbol'): SVGSVGElement {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('viewBox', '0 0 20 20');
  svg.setAttribute('aria-hidden', 'true');
  svg.setAttribute('focusable', 'false');
  svg.setAttribute('class', className);
  svg.innerHTML = SYMBOL_MARKUP[id];
  return svg;
}

export function setSymbolBadge(container: HTMLElement, id: SymbolId): void {
  const tone = symbolTone(id);
  container.dataset.tone = tone;
  container.dataset.symbol = id;
  container.replaceChildren(createSymbolElement(id, 'ppm-symbol'));
}
