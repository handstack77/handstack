'use strict';
let $ACC060 = {
    prop: {
        partner: null,
        paymentKey: ''
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Balance' }],
            callback() {
                $acc.updateGridState('grdBalance', 'lblBalanceCount', 'divBalanceEmpty');
                $this.method.selectPartner(null);
            }
        }
    },

    hook: {
        pageLoad() {
            $acc.start(() => syn.$w.transactionAction('LD01'));
        }
    },

    event: {
        btnSearch_click() {
            syn.$w.transactionAction('LD01');
        },

        grdBalance_cellClick({ item: row }) {
            if (row._$isBranch || row._$isGroupSumField) {
                return;
            }

            $this.method.selectPartner(row);
        },

        async btnPay_click() {
            const amount = Number(syn.$l.get('txtAmount').value.replaceAll(',', ''));
            if (Number.isInteger(amount) == false || amount <= 0) {
                syn.$w.alert('금액은 1원 이상의 정수로 입력하세요');
                return;
            }

            const [payment] = await $acc.call({
                functionID: 'MD01',
                values: { PartnerCode: $this.prop.partner.PartnerCode, PaymentDate: syn.uicontrols.$datepicker.getValue('dtpPaymentDate'), Amount: amount, PaymentKey: $this.prop.paymentKey },
                outputs: ['Form']
            }) || [];
            if (payment) {
                syn.$w.notify('success', `${payment.JournalNo} 전표를 작성했습니다. 전표·승인 화면에서 승인을 요청하세요`);
                syn.$w.transactionAction('LD01');
            }
        }
    },

    method: {
        selectPartner(partner) {
            $this.prop.partner = partner;
            $this.prop.paymentKey = $acc.newKey();
            syn.$l.get('lblPartner').textContent = partner ? `${partner.PartnerName} ${partner.PartnerType == 'C' ? '수금' : '지급'}` : '거래처를 선택하세요';
            syn.$l.get('txtAmount').value = partner && partner.AvailableAmount > 0 ? partner.AvailableAmount : '';
            syn.$l.get('btnPay').disabled = partner == null || partner.AvailableAmount <= 0;
        }
    }
};
