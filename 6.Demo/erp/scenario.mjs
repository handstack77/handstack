const row = (values) => [{ type: 'Row', rows: [values] }];
const localDate = (days = 0) => {
    const date = new Date(Date.now() + days * 86400000);
    return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
};

export default async function ({ assert, check, call, callFail }) {
    const workflow = (functionID, values) => ['ERP', 'ERP030', functionID, { inputs: row(values), outputs: ['Form'], endpoint: 'workflow', commandType: 'W' }];
    const onHand = async (itemCode) => {
        const [items] = await call('ERP', 'ERP020', 'LD01', { inputs: row({ ItemType: '', Keyword: itemCode, ShortageYN: '' }), outputs: ['Grid'] });
        return items[0].OnHand;
    };
    const saveOrder = async (header, lines) => {
        const values = { OrderNo: '', OrderDate: localDate(), DueDate: localDate(7), PartnerCode: 'C001', Remark: '', ...header };
        const [saved] = await call('ERP', 'ERP031', 'MD01', {
            inputs: [{ type: 'Row', rows: [values] }, { type: 'List', rows: lines.map((line) => ({ Flag: 'C', OrderNo: '', ...line })) }, { type: 'Row', rows: [{ OrderNo: '' }] }],
            outputs: ['Form']
        });
        return saved;
    };

    await check('워크플로로 공통 기준정보와 ERP 표본 데이터를 초기화한다', async () => {
        const [ready] = await call('ERP', 'ERP000', 'ZW01', { inputs: row({ Reset: 'Y' }), outputs: ['Form'], endpoint: 'workflow', commandType: 'W' });
        assert.equal(ready.ReadyYN, 'Y');
    });

    await check('대시보드 거래 하나로 네 개의 결과를 조회한다', async () => {
        const data = await call('ERP', 'ERP000', 'LD01', { inputs: row({ Dummy: '' }), outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
        assert.equal(data.length, 4);
        assert.equal(data[0].OpenOrders, 1);
        assert.ok(data[1].length >= 5);
        assert.equal(data[0].ShortageItems, data[3].length);
    });

    await check('거래처를 등록, 수정, 삭제하고 이력이 있으면 사용 중지한다', async () => {
        const partner = { PartnerCode: 'C900', PartnerName: '시험 거래처', PartnerType: 'C', BizNo: '', Grade: 'C', CreditLimit: 1000, ContactName: '', Phone: '', Email: '', UseYN: 'Y' };
        const save = (rows) => call('ERP', 'ERP010', 'MD01', { inputs: [{ type: 'List', rows }] });
        const find = async (keyword) => (await call('ERP', 'ERP010', 'LD01', { inputs: row({ PartnerType: '', UseYN: '', Keyword: keyword }), outputs: ['Grid'] }))[0];
        await save([{ Flag: 'C', ...partner }]);
        await save([{ Flag: 'U', ...partner, CreditLimit: 5000 }]);
        assert.equal((await find('C900'))[0].CreditLimit, 5000);
        await save([{ Flag: 'D', ...partner }]);
        assert.equal((await find('C900')).length, 0);
        const [used] = await find('C001');
        await save([{ Flag: 'D', ...used }]);
        assert.equal((await find('C001'))[0].UseYN, 'N');
        await save([{ Flag: 'U', ...used }]);
        assert.equal((await find('C001'))[0].UseYN, 'Y');
    });

    let quote;
    await check('C# 함수가 등급 할인과 수량 할인을 더해 견적을 계산한다', async () => {
        const lines = [{ LineNo: 1, ItemCode: 'FG-100', Qty: 50 }, { LineNo: 2, ItemCode: 'FG-300', Qty: 2 }];
        quote = await call('ERP', 'ERP031', 'GF01', { inputs: row({ PartnerCode: 'C001', LinesJson: JSON.stringify(lines) }), outputs: ['Grid', 'Form'], commandType: 'F' });
        assert.deepEqual(quote[0].map((line) => line.DiscountRate), [8, 5]);
        assert.equal(quote[1].SupplyAmount, 50 * 45000 * 0.92 + 2 * 180000 * 0.95);
        await callFail('수량은 1 이상', 'ERP', 'ERP031', 'GF01', { inputs: row({ PartnerCode: 'C001', LinesJson: '[{"ItemCode":"FG-100","Qty":0}]' }), outputs: ['Grid', 'Form'], commandType: 'F' });
    });

    let order;
    await check('수주 번호를 채번하고 서버가 계산한 합계가 견적과 같다', async () => {
        order = await saveOrder({}, quote[0].map(({ LineNo, ItemCode, Qty, UnitPrice, DiscountRate }) => ({ LineNo, ItemCode, Qty, UnitPrice, DiscountRate })));
        assert.match(order.OrderNo, /^SO\d{8}-\d{3}$/);
        assert.equal(order.TotalAmount, quote[1].TotalAmount);
    });

    await check('품목 하나가 잘못되면 수주 머리글과 번호까지 함께 되돌린다', async () => {
        const [before] = await call('ERP', 'ERP030', 'LD01', { inputs: row({ StartDate: localDate(), EndDate: localDate(), Keyword: '', Status: '' }), outputs: ['Grid'] });
        await callFail('CHECK constraint failed', 'ERP', 'ERP031', 'MD01', {
            inputs: [{ type: 'Row', rows: [{ OrderNo: '', OrderDate: localDate(), DueDate: localDate(7), PartnerCode: 'C001', Remark: '' }] },
                { type: 'List', rows: [{ Flag: 'C', OrderNo: '', LineNo: 1, ItemCode: 'FG-100', Qty: 1, UnitPrice: 45000, DiscountRate: 0 }, { Flag: 'C', OrderNo: '', LineNo: 2, ItemCode: 'FG-200', Qty: -5, UnitPrice: 52000, DiscountRate: 0 }] },
                { type: 'Row', rows: [{ OrderNo: '' }] }],
            outputs: ['Form']
        });
        const [after] = await call('ERP', 'ERP030', 'LD01', { inputs: row({ StartDate: localDate(), EndDate: localDate(), Keyword: '', Status: '' }), outputs: ['Grid'] });
        assert.equal(after.length, before.length);
        const next = await saveOrder({}, [{ LineNo: 1, ItemCode: 'FG-100', Qty: 1, UnitPrice: 45000, DiscountRate: 0 }]);
        assert.equal(Number(next.OrderNo.slice(-3)), Number(order.OrderNo.slice(-3)) + 1);
    });

    await check('작성 중인 수주는 품목을 수정하고 삭제할 수 있다', async () => {
        const saved = await saveOrder({}, [{ LineNo: 1, ItemCode: 'FG-100', Qty: 1, UnitPrice: 45000, DiscountRate: 0 }, { LineNo: 2, ItemCode: 'FG-200', Qty: 1, UnitPrice: 52000, DiscountRate: 0 }]);
        const [changed] = await call('ERP', 'ERP031', 'MD01', {
            inputs: [{ type: 'Row', rows: [{ OrderNo: saved.OrderNo, OrderDate: localDate(), DueDate: localDate(3), PartnerCode: 'C002', Remark: '변경' }] },
                { type: 'List', rows: [{ Flag: 'U', OrderNo: saved.OrderNo, LineNo: 1, ItemCode: 'FG-100', Qty: 3, UnitPrice: 45000, DiscountRate: 0 }, { Flag: 'D', OrderNo: saved.OrderNo, LineNo: 2, ItemCode: 'FG-200', Qty: 1, UnitPrice: 52000, DiscountRate: 0 }] },
                { type: 'Row', rows: [{ OrderNo: saved.OrderNo }] }],
            outputs: ['Form']
        });
        assert.equal(changed.OrderNo, saved.OrderNo);
        assert.equal(changed.SupplyAmount, 135000);
        const [headerOnly] = await call('ERP', 'ERP031', 'MD01', {
            inputs: [{ type: 'Row', rows: [{ OrderNo: saved.OrderNo, OrderDate: localDate(), DueDate: localDate(4), PartnerCode: 'C002', Remark: '납기만 변경' }] }, { type: 'List', rows: [] }, { type: 'Row', rows: [{ OrderNo: saved.OrderNo }] }],
            outputs: ['Form']
        });
        assert.equal(headerOnly.SupplyAmount, 135000);
        const [detail] = await call('ERP', 'ERP031', 'GD01', { inputs: row({ OrderNo: saved.OrderNo }), outputs: ['Form', 'Grid'] });
        assert.equal(detail.Remark, '납기만 변경');
        await callFail('수주를 찾을 수 없습니다', 'ERP', 'ERP031', 'GD01', { inputs: row({ OrderNo: 'SO00000000-000' }), outputs: ['Form', 'Grid'] });
        await call('ERP', 'ERP030', 'UD03', { inputs: row({ OrderNo: saved.OrderNo }) });
        await callFail('작성 중인 수주만 확정', ...workflow('UW01', { OrderNo: saved.OrderNo }));
        await callFail('작성 중인 수주만 수정', 'ERP', 'ERP031', 'MD01', {
            inputs: [{ type: 'Row', rows: [{ OrderNo: saved.OrderNo, OrderDate: localDate(), DueDate: localDate(4), PartnerCode: 'C002', Remark: '취소 뒤 변경' }] }, { type: 'List', rows: [] }, { type: 'Row', rows: [{ OrderNo: saved.OrderNo }] }],
            outputs: ['Form']
        });
    });

    await check('여신 한도를 넘는 수주는 확정할 수 없다', async () => {
        const big = await saveOrder({ PartnerCode: 'C004' }, [{ LineNo: 1, ItemCode: 'FG-100', Qty: 60, UnitPrice: 45000, DiscountRate: 0 }]);
        await callFail('여신 한도를 넘습니다', ...workflow('UW01', { OrderNo: big.OrderNo }));
        await call('ERP', 'ERP030', 'UD01', { inputs: row({ OrderNo: big.OrderNo }) });
        const [state] = await call('ERP', 'ERP030', 'GD02', { inputs: row({ OrderNo: big.OrderNo }), outputs: ['Form'] });
        assert.equal(state.Status, 'DRAFT');
    });

    await check('확정과 출하 워크플로가 재고, 원장, 이벤트를 함께 바꾼다', async () => {
        const before = await onHand('FG-100');
        await callFail('확정된 수주만 출하', ...workflow('UW02', { OrderNo: order.OrderNo }));
        await call(...workflow('UW01', { OrderNo: order.OrderNo }));
        const [shipped] = await call(...workflow('UW02', { OrderNo: order.OrderNo }));
        assert.equal(shipped.Status, 'SHIPPED');
        assert.equal(await onHand('FG-100'), before - 50);
        const [ledger] = await call('ERP', 'ERP020', 'LD02', { inputs: row({ ItemCode: 'FG-100' }), outputs: ['Grid'] });
        assert.equal(ledger[0].DocNo, order.OrderNo);
        assert.equal(ledger[0].BalanceQty, before - 50);
        const [events] = await call('DMO', 'DMO000', 'LD01', { inputs: row({ Dummy: '' }), outputs: ['Grid'] });
        assert.equal(events.filter((event) => event.DocNo === order.OrderNo && event.EventType === 'SALES_SHIPPED').length, 2);
    });

    await check('재고가 부족하면 워크플로와 데이터베이스가 모두 출하를 막는다', async () => {
        const before = await onHand('FG-300');
        const large = await saveOrder({ PartnerCode: 'C001' }, [{ LineNo: 1, ItemCode: 'FG-300', Qty: before + 1, UnitPrice: 1000, DiscountRate: 0 }]);
        await call(...workflow('UW01', { OrderNo: large.OrderNo }));
        await callFail('재고가 부족한 품목', ...workflow('UW02', { OrderNo: large.OrderNo }));
        await callFail('재고가 부족해 처리할 수 없습니다', 'ERP', 'ERP030', 'UD02', { inputs: row({ OrderNo: large.OrderNo }) });
        assert.equal(await onHand('FG-300'), before);
        const [state] = await call('ERP', 'ERP030', 'GD02', { inputs: row({ OrderNo: large.OrderNo }), outputs: ['Form'] });
        assert.equal(state.Status, 'CONFIRMED');
    });

    await check('부족 품목을 공급사별로 발주하고 입고하면 재고가 늘어난다', async () => {
        const [suggestions] = await call('ERP', 'ERP040', 'LD01', { inputs: row({ Dummy: '' }), outputs: ['Grid'] });
        assert.ok(suggestions.length >= 2);
        const before = await onHand(suggestions[0].ItemCode);
        const [created] = await call('ERP', 'ERP040', 'MD01', {
            inputs: [{ type: 'Row', rows: [{ BatchNo: '' }] }, { type: 'List', rows: suggestions.map(({ ItemCode, Qty }) => ({ SelectYN: '1', BatchNo: '', ItemCode, Qty })) }, { type: 'Row', rows: [{ BatchNo: '' }] }],
            outputs: ['Form']
        });
        assert.equal(created.PurchaseCount, new Set(suggestions.map((item) => item.VendorCode)).size);
        const [rest] = await call('ERP', 'ERP040', 'LD01', { inputs: row({ Dummy: '' }), outputs: ['Grid'] });
        assert.equal(rest.length, 0);
        const purchaseNo = `${created.BatchNo}-${suggestions[0].VendorCode}`;
        await call('ERP', 'ERP040', 'UD01', { inputs: row({ PurchaseNo: purchaseNo }), outputs: ['Form'] });
        assert.equal(await onHand(suggestions[0].ItemCode), before + suggestions[0].Qty);
        await callFail('이미 입고한 발주', 'ERP', 'ERP040', 'UD01', { inputs: row({ PurchaseNo: purchaseNo }), outputs: ['Form'] });
        assert.equal(await onHand(suggestions[0].ItemCode), before + suggestions[0].Qty);
    });

    await check('실사 수량으로 재고를 조정하고 같은 수량이면 원장을 남기지 않는다', async () => {
        const adjust = (countedQty) => call('ERP', 'ERP020', 'MD01', { inputs: row({ ItemCode: 'SF-110', CountedQty: countedQty, Remark: '월말 실사' }), outputs: ['Form'] });
        const [stock] = await adjust(77);
        assert.equal(stock.OnHand, 77);
        const ledgerCount = async () => (await call('ERP', 'ERP020', 'LD02', { inputs: row({ ItemCode: 'SF-110' }), outputs: ['Grid'] }))[0].length;
        const count = await ledgerCount();
        await adjust(77);
        assert.equal(await ledgerCount(), count);
    });
}
