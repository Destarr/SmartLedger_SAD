<script setup lang="ts">
import LedgerLayout from '../LedgerLayout.vue'
import BudgetPanel from '../BudgetPanel.vue'
import { useSession } from '../stores/session'

const session = useSession()
session.scope = 'personal'
</script>

<template>
  <LedgerLayout title="个人预算" fixed-scope>
    <BudgetPanel :key="session.month" :month="session.month" scope="personal" />
  </LedgerLayout>
</template>
