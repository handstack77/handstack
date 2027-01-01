require('syn');

const WARMUP_MONTHS = 3;

const movingAverage = (values) => values.slice(-3).reduce((sum, value) => sum + value, 0) / Math.min(values.length, 3);

const smoothing = (alpha) => (values) => values.reduce((level, value) => level + alpha * (value - level));

const trendSmoothing = (values) => {
    let level = values[0];
    let trend = values[1] - values[0];
    for (const value of values.slice(1)) {
        const previousLevel = level;
        level = 0.5 * value + 0.5 * (level + trend);
        trend = 0.3 * (level - previousLevel) + 0.7 * trend;
    }

    return level + trend;
};

const METHODS = [
    { name: '3개월 이동 평균', forecast: movingAverage },
    { name: '지수 평활(0.3)', forecast: smoothing(0.3) },
    { name: '추세 평활(0.5, 0.3)', forecast: trendSmoothing }
];

const errorRate = (values, forecast) => {
    const errors = [];
    for (let index = WARMUP_MONTHS; index < values.length; index++) {
        if (values[index] > 0) {
            errors.push(Math.abs(values[index] - forecast(values.slice(0, index))) / values[index]);
        }
    }

    return errors.length == 0 ? null : errors.reduce((sum, value) => sum + value, 0) / errors.length * 100;
};

module.exports = {
    GF01: (callback, moduleID, parameters, dataContext) => {
        const history = JSON.parse($array.getValue(parameters, 'History'));
        const items = new Map();
        for (const row of history) {
            items.set(row.ItemCode, [...(items.get(row.ItemCode) || []), row]);
        }

        const forecasts = [...items].map(([itemCode, rows]) => {
            const values = rows.sort((left, right) => left.SalesMonth.localeCompare(right.SalesMonth)).map((row) => Number(row.Qty));
            if (values.length <= WARMUP_MONTHS) {
                throw new Error(`${itemCode}의 판매 이력이 부족합니다. ${WARMUP_MONTHS + 1}개월 이상 필요합니다`);
            }

            const [best] = METHODS
                .map((method) => ({ ...method, error: errorRate(values, method.forecast) }))
                .sort((left, right) => (left.error ?? Infinity) - (right.error ?? Infinity));
            return {
                ItemCode: itemCode,
                BaseQty: Math.max(0, Math.round(best.forecast(values))),
                Method: best.name,
                ErrorRate: best.error == null ? 0 : Math.round(best.error * 10) / 10
            };
        });

        callback(null, { DataTable1: [{ ForecastJson: JSON.stringify(forecasts) }] });
    }
};
