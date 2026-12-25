// The parts of ES2015's library that RxJS and checks.mjs use, for engines that stop at ES5.
var globalThis = this;
if (typeof Set === 'undefined') {
  globalThis.Set = function Set() { this.items = []; };
  Set.prototype.has = function (x) { return this.items.indexOf(x) >= 0; };
  Set.prototype.add = function (x) { if (!this.has(x)) this.items.push(x); return this; };
}
if (!Object.assign) Object.assign = function (to, from) { for (var k in from) to[k] = from[k]; return to; };
if (!Object.entries) Object.entries = function (o) { return Object.keys(o).map(function (k) { return [k, o[k]]; }); };
if (!Object.fromEntries) Object.fromEntries = function (list) { var o = {}; list.forEach(function (p) { o[p[0]] = p[1]; }); return o; };
if (typeof Map === 'undefined') {
  globalThis.Map = function Map() { this.keys = []; this.items = []; };
  Map.prototype.set = function (k, v) {
    var i = this.keys.indexOf(k);
    if (i < 0) i = this.keys.push(k) - 1;
    this.items[i] = v;
    return this;
  };
  Map.prototype.get = function (k) { return this.items[this.keys.indexOf(k)]; };
  Map.prototype['delete'] = function (k) {
    var i = this.keys.indexOf(k);
    if (i >= 0) { this.keys.splice(i, 1); this.items.splice(i, 1); }
    return i >= 0;
  };
  Map.prototype.values = function () { return this.items.slice(); };
}
if (!Array.from) {
  Array.from = function (list) {
    if (typeof list.next !== 'function') return list.slice();
    for (var out = [], step = list.next(); !step.done; step = list.next()) out.push(step.value);
    return out;
  };
}
if (!Number.isFinite) Number.isFinite = function (n) { return typeof n === 'number' && isFinite(n); };
