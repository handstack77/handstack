const patterns = [
    '212222', '222122', '222221', '121223', '121322', '131222', '122213', '122312', '132212', '221213',
    '221312', '231212', '112232', '122132', '122231', '113222', '123122', '123221', '223211', '221132',
    '221231', '213212', '223112', '312131', '311222', '321122', '321221', '312212', '322112', '322211',
    '212123', '212321', '232121', '111323', '131123', '131321', '112313', '132113', '132311', '211313',
    '231113', '231311', '112133', '112331', '132131', '113123', '113321', '133121', '313121', '211331',
    '231131', '213113', '213311', '213131', '311123', '311321', '331121', '312113', '312311', '332111',
    '314111', '221411', '431111', '111224', '111422', '121124', '121421', '141122', '141221', '112214',
    '112412', '122114', '122411', '142112', '142211', '241211', '221114', '413111', '241112', '134111',
    '111242', '121142', '121241', '114212', '124112', '124211', '411212', '421112', '421211', '212141',
    '214121', '412121', '111143', '111341', '131141', '114113', '114311', '411113', '411311', '113141',
    '114131', '311141', '411131', '211412', '211214', '211232', '2331112'
];
const startB = 104;
const stop = 106;

const [barcode = '', title = '', detail = ''] = process.argv.slice(2);
if (/^[\x20-\x7e]{1,30}$/.test(barcode) === false) {
    console.error('바코드에는 영문, 숫자, 기호를 1자 이상 30자 이하로 쓸 수 있습니다');
    process.exit(2);
}

const escapeXml = (text) => text.replace(/[<>&"']/g, (char) => `&#${char.codePointAt(0)};`);
const values = [...barcode].map((char) => char.codePointAt(0) - 32);
const checksum = values.reduce((sum, value, index) => sum + value * (index + 1), startB) % 103;
const modules = [startB, ...values, checksum, stop].map((value) => patterns[value]).join('');

const unit = 2;
const quietZone = 10 * unit;
let x = quietZone;
let bars = '';
[...modules].forEach((width, index) => {
    const size = Number(width) * unit;
    if (index % 2 === 0) {
        bars += `<rect x="${x}" y="70" width="${size}" height="70"/>`;
    }

    x += size;
});

const width = Math.max(x + quietZone, 360);
const offset = (width - x - quietZone) / 2;
process.stdout.write(`<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="180" viewBox="0 0 ${width} 180" font-family="sans-serif">
<rect width="${width}" height="180" fill="#ffffff"/>
<text x="${width / 2}" y="28" text-anchor="middle" font-size="18" font-weight="bold">${escapeXml(title)}</text>
<text x="${width / 2}" y="54" text-anchor="middle" font-size="14">${escapeXml(detail)}</text>
<g transform="translate(${offset} 0)">${bars}</g>
<text x="${width / 2}" y="164" text-anchor="middle" font-size="16" font-family="monospace">${escapeXml(barcode)}</text>
</svg>
`);
