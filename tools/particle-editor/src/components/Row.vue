<script setup lang="ts">
defineProps<{ label: string; help?: string; unit?: string; issue?: string }>();
</script>

<template>
  <div class="field" :class="{ 'has-issue': issue }">
    <label :title="help">{{ label }}<span v-if="help" class="q">?</span></label>
    <div class="control">
      <slot />
      <span v-if="unit" class="unit">{{ unit }}</span>
      <div v-if="issue" class="issue small">{{ issue }}</div>
    </div>
  </div>
</template>
